using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tray;

/// <summary>
/// Ícone da Agenda da Estética perto do relógio: verde = no ar, amarelo = no ar com atenção, vermelho = fora do ar,
/// cinza = serviço parado. Avisa quando cai e quando volta; o menu abre o monitor, a agenda, faz backup e reinicia o serviço.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\AgendaEstetica.Monitor", out var first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        var capture = Array.IndexOf(args, "--captura");
        if (capture >= 0)
        {
            TrayContext.Capture(args.ElementAtOrDefault(capture + 1) ?? ".");
            return;
        }
        Application.Run(new TrayContext(args));
    }
}

internal enum State { Unknown, Ok, Warning, Down, Stopped }

internal sealed class TrayContext : ApplicationContext
{
    private const string ServiceName = "AgendaEstetica";
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _header, _start, _stop, _restart, _backup, _app;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(4) };
    private readonly string _apiDir;
    private int _port = 5000;
    private string? _logs, _backups;
    private State _state = State.Unknown;
    private int _downCount;
    private IntPtr _hIcon;
    private bool _busy;
    private bool _captureMode;

    public TrayContext(string[] args)
    {
        var baseDir = AppContext.BaseDirectory;
        _apiDir = Arg(args, "--api") ?? Path.GetFullPath(Path.Combine(baseDir, "..", "api"));
        if (int.TryParse(Arg(args, "--porta"), out var p)) _port = p;
        ReadSettings();

        _header = new ToolStripMenuItem("Agenda da Estética") { Enabled = false };
        _start = new ToolStripMenuItem("Iniciar a API", null, (_, _) => ServiceCommand("Start-Service"));
        _stop = new ToolStripMenuItem("Parar a API", null, (_, _) => ServiceCommand("Stop-Service"));
        _restart = new ToolStripMenuItem("Reiniciar a API", null, (_, _) => ServiceCommand("Restart-Service"));
        _backup = new ToolStripMenuItem("Fazer backup agora", null, async (_, _) => await BackupAsync());
        var appExe = Path.GetFullPath(Path.Combine(baseDir, "..", "app", "agenda_estetica.exe"));
        _app = new ToolStripMenuItem("Abrir o app do Windows", null, (_, _) => Open(appExe)) { Visible = File.Exists(appExe) };

        var menu = new ContextMenuStrip();
        menu.Items.AddRange([
            _header,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Abrir o monitor", null, (_, _) => Open($"http://localhost:{_port}/monitor")) { Font = new Font(menu.Font, FontStyle.Bold) },
            new ToolStripMenuItem("Abrir a agenda no navegador", null, (_, _) => Open($"http://localhost:{_port}/")),
            _app,
            new ToolStripMenuItem("Endereços para o celular", null, (_, _) => ShowAddresses()),
            new ToolStripSeparator(),
            _backup,
            new ToolStripMenuItem("Pasta dos backups", null, (_, _) => OpenFolder(_backups)),
            new ToolStripMenuItem("Pasta dos logs", null, (_, _) => OpenFolder(_logs)),
            new ToolStripSeparator(),
            _restart, _stop, _start,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Fechar este ícone", null, (_, _) => Quit()),
        ]);
        menu.Opening += (_, _) => UpdateServiceItems();

        _icon = new NotifyIcon { ContextMenuStrip = menu, Visible = true, Text = "Agenda da Estética: verificando…" };
        _icon.DoubleClick += (_, _) => Open($"http://localhost:{_port}/monitor");
        _icon.BalloonTipClicked += (_, _) => Open($"http://localhost:{_port}/monitor");
        SetIcon(State.Unknown);

        _timer = new System.Windows.Forms.Timer { Interval = 5000 };
        _timer.Tick += async (_, _) => await CheckAsync();
        _timer.Start();
        _ = CheckAsync();
    }

    /// <summary>Para o manual: salva as cores do ícone e o menu (como fica com a API no ar) em PNG e sai.</summary>
    internal static void Capture(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var (state, name) in new[] { (State.Ok, "verde"), (State.Warning, "amarelo"), (State.Down, "vermelho"), (State.Stopped, "cinza") })
        {
            using var b = Draw(state, 64);
            b.Save(Path.Combine(folder, $"icone-{name}.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        using var ctx = new TrayContext([]);
        ctx._icon.Visible = false;
        ctx._captureMode = true;
        ctx._backup.Enabled = true;
        ctx._timer.Stop();
        ctx._header.Text = "Agenda da Estética: no ar · CPU 2% · 180 MB · 3 aparelho(s)";
        ctx._start.Visible = false;
        ctx._stop.Visible = true;
        ctx._restart.Visible = true;
        ctx._app.Visible = true;
        var menu = ctx._icon.ContextMenuStrip!;
        menu.Show(new Point(-4000, -4000));
        Application.DoEvents();
        using var shot = new Bitmap(menu.Width, menu.Height);
        menu.DrawToBitmap(shot, new Rectangle(0, 0, menu.Width, menu.Height));
        menu.Close();
        shot.Save(Path.Combine(folder, "menu.png"), System.Drawing.Imaging.ImageFormat.Png);
    }

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 ? args.ElementAtOrDefault(i + 1) : null;
    }

    /// <summary>Porta, pasta de logs e de backups do appsettings.Production.json que o instalador gravou.</summary>
    private void ReadSettings()
    {
        try
        {
            var path = Path.Combine(_apiDir, "appsettings.Production.json");
            if (!File.Exists(path)) return;
            var root = JsonNode.Parse(File.ReadAllText(path));
            var urls = (string?)root?["Urls"];
            if (urls is not null && int.TryParse(urls.Split(':').Last().Split(';')[0].TrimEnd('/'), out var port)) _port = port;
            _logs = (string?)root?["Logs"]?["Pasta"];
            _backups = (string?)root?["Backup"]?["Pasta"];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
    }

    private static ServiceControllerStatus? ServiceStatus()
    {
        try
        {
            using var sc = new ServiceController(ServiceName);
            return sc.Status;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private void UpdateServiceItems()
    {
        if (_captureMode) return;
        var st = ServiceStatus();
        var installed = st is not null;
        _start.Visible = installed && st == ServiceControllerStatus.Stopped;
        _stop.Visible = installed && st == ServiceControllerStatus.Running;
        _restart.Visible = installed && st == ServiceControllerStatus.Running;
        _backup.Enabled = _state is State.Ok or State.Warning && !_busy;
    }

    private async Task CheckAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            ReadSettings();
            State state;
            string text;
            try
            {
                var s = await _http.GetFromJsonAsync<JsonObject>($"http://localhost:{_port}/api/monitor/status");
                var status = (string?)s?["status"];
                var cpu = (double?)s?["cpu"] ?? 0;
                var mem = (double?)s?["memoriaMb"] ?? 0;
                var devices = (long?)s?["aparelhos"] ?? 0;
                state = status == "ok" ? State.Ok : status == "atencao" ? State.Warning : State.Down;
                text = state switch
                {
                    State.Ok => "no ar",
                    State.Warning => "no ar, com atenção",
                    _ => "sem banco de dados",
                } + $" · CPU {cpu:0}% · {mem:0} MB · {devices} aparelho(s)";
                _downCount = 0;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
            {
                var st = ServiceStatus();
                if (st is ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending)
                {
                    state = State.Stopped;
                    text = "serviço parado";
                }
                else if (st is ServiceControllerStatus.StartPending)
                {
                    state = State.Unknown;
                    text = "ligando…";
                }
                else
                {
                    // Uma falha isolada (API ocupada) não vira alarme: só depois de 3 seguidas (15 s).
                    _downCount++;
                    state = _downCount >= 3 ? State.Down : _state == State.Unknown ? State.Unknown : _state;
                    text = _downCount >= 3 ? "fora do ar" : "sem resposta, conferindo…";
                }
            }

            _header.Text = $"Agenda da Estética: {text}";
            var tip = $"Agenda da Estética: {text}";
            _icon.Text = tip.Length > 127 ? tip[..127] : tip;
            if (state != _state)
            {
                var previous = _state;
                SetIcon(state);
                _state = state;
                if (state is State.Down or State.Stopped && previous is State.Ok or State.Warning)
                    _icon.ShowBalloonTip(8000, "Agenda da Estética fora do ar",
                        state == State.Stopped ? "O serviço da API está parado. Clique com o botão direito no ícone para iniciar."
                            : "A API parou de responder. O Windows tenta religar sozinho; se não voltar, reinicie pelo ícone.", ToolTipIcon.Error);
                else if (state is State.Ok && previous is State.Down or State.Stopped)
                    _icon.ShowBalloonTip(5000, "Agenda da Estética de volta", "A API voltou a responder.", ToolTipIcon.Info);
                else if (state is State.Warning && previous is State.Ok)
                    _icon.ShowBalloonTip(6000, "Agenda da Estética: atenção", "Há mensagens com falha ou fila atrasada. Veja no monitor.", ToolTipIcon.Warning);
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task BackupAsync()
    {
        _icon.ShowBalloonTip(3000, "Backup", "Fazendo o backup do banco…", ToolTipIcon.Info);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            var r = await http.PostAsync($"http://localhost:{_port}/api/monitor/backup", null);
            var j = await r.Content.ReadFromJsonAsync<JsonObject>();
            if (r.IsSuccessStatusCode)
                _icon.ShowBalloonTip(6000, "Backup conferido", $"{(string?)j?["file"]} ({(double?)j?["sizeMb"] ?? 0:0.#} MB)", ToolTipIcon.Info);
            else
                _icon.ShowBalloonTip(8000, "O backup falhou", (string?)j?["error"] ?? $"Erro {(int)r.StatusCode}", ToolTipIcon.Error);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _icon.ShowBalloonTip(6000, "O backup falhou", "A API não respondeu.", ToolTipIcon.Error);
        }
    }

    /// <summary>Mexer no serviço pede administrador: o Windows mostra o aviso (UAC).</summary>
    private void ServiceCommand(string cmdlet)
    {
        try
        {
            Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -WindowStyle Hidden -Command \"{cmdlet} -Name {ServiceName}\"")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            _downCount = 0;
            SetIcon(State.Unknown);
            _state = State.Unknown;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Cancelou o aviso do administrador.
        }
    }

    private void ShowAddresses()
    {
        var ips = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254."))
            .Select(a => $"http://{a.Address}:{_port}")
            .Distinct()
            .ToList();
        if (ips.Count > 0) Clipboard.SetText(ips[0]);
        MessageBox.Show(
            "No celular (na mesma rede Wi-Fi), use como servidor ao entrar no app:\n\n" + string.Join("\n", ips) +
            (ips.Count > 0 ? "\n\nO primeiro endereço foi copiado." : "\n\nSem rede: conecte o computador ao Wi-Fi ou cabo."),
            "Agenda da Estética", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    private static void OpenFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            MessageBox.Show("Pasta não encontrada (a API cria na primeira vez que usa).", "Agenda da Estética");
            return;
        }
        Open(folder);
    }

    /// <summary>O ícone (quadrado laranja com "A" e a bolinha da situação) no tamanho pedido.</summary>
    internal static Bitmap Draw(State state, int px = 32)
    {
        var dot = state switch
        {
            State.Ok => Color.FromArgb(63, 191, 127),
            State.Warning => Color.FromArgb(232, 177, 58),
            State.Down => Color.FromArgb(229, 83, 75),
            State.Stopped => Color.FromArgb(140, 146, 156),
            _ => Color.FromArgb(90, 162, 240),
        };
        var bmp = new Bitmap(px, px);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.ScaleTransform(px / 32f, px / 32f);
        using var path = Rounded(new Rectangle(1, 1, 28, 28), 7);
        using var bg = new SolidBrush(Color.FromArgb(240, 138, 60));
        g.FillPath(bg, path);
        using var font = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel);
        using var ink = new SolidBrush(Color.FromArgb(20, 20, 20));
        var size = g.MeasureString("A", font);
        g.DrawString("A", font, ink, (30 - size.Width) / 2 + 0.5f, (30 - size.Height) / 2);
        using var ring = new SolidBrush(Color.FromArgb(24, 24, 24));
        g.FillEllipse(ring, 17, 17, 15, 15);
        using var d = new SolidBrush(dot);
        g.FillEllipse(d, 19, 19, 11, 11);
        return bmp;
    }

    private void SetIcon(State state)
    {
        using var bmp = Draw(state);
        var h = bmp.GetHicon();
        var old = _icon.Icon;
        _icon.Icon = Icon.FromHandle(h);
        old?.Dispose();
        if (_hIcon != IntPtr.Zero) DestroyIcon(_hIcon);
        _hIcon = h;
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        var d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private void Quit()
    {
        _timer.Stop();
        _icon.Visible = false;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _icon.Dispose();
            _http.Dispose();
            if (_hIcon != IntPtr.Zero) DestroyIcon(_hIcon);
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
