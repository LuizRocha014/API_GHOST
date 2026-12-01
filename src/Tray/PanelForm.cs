using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net.Http.Json;
using System.ServiceProcess;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tray;

/// <summary>
/// Painel do servidor: mostra se a agenda está ligada ou desligada e desde quando, liga, desliga e reinicia, e lista o
/// histórico de quando ligou, desligou ou caiu.
/// </summary>
internal sealed class PanelForm : Form
{
    private static readonly Color Green = Color.FromArgb(46, 160, 67);
    private static readonly Color Amber = Color.FromArgb(214, 150, 20);
    private static readonly Color Red = Color.FromArgb(207, 34, 46);
    private static readonly Color Gray = Color.FromArgb(110, 118, 129);
    private static readonly Color Blue = Color.FromArgb(9, 105, 218);

    private readonly ServerSettings _settings;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 3000 };
    private readonly Panel _banner = new() { Dock = DockStyle.Top, Height = 118, Padding = new Padding(20, 14, 20, 10) };
    private readonly Label _state = new() { AutoSize = true, Font = new Font("Segoe UI", 22, FontStyle.Bold), Location = new Point(84, 12) };
    private readonly Label _since = new() { AutoSize = true, Font = new Font("Segoe UI", 11.5f), Location = new Point(87, 56) };
    private readonly Label _info = new() { AutoSize = true, Font = new Font("Segoe UI", 9.5f), Location = new Point(87, 84) };
    private readonly Button _start = Btn("▶  Ligar");
    private readonly Button _stop = Btn("■  Desligar");
    private readonly Button _restart = Btn("⟳  Reiniciar");
    private readonly Label _message = new() { Dock = DockStyle.Top, Height = 28, Padding = new Padding(22, 6, 0, 0), Font = new Font("Segoe UI", 10f) };
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable,
        Font = new Font("Segoe UI", 10f), BorderStyle = BorderStyle.None,
    };
    private Color _dot = Blue;
    private bool _busy, _refreshing;
    private string _lastHistoryKey = "";

    /// <summary>Já mostrou a situação pelo menos uma vez.</summary>
    public bool Loaded { get; private set; }

    public PanelForm(ServerSettings settings, Icon? icon)
    {
        _settings = settings;
        Text = "Agenda da Estética: painel do servidor";
        if (icon is not null) Icon = icon;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Font = new Font("Segoe UI", 10f);
        BackColor = Color.White;
        ClientSize = new Size(900, 580);
        MinimumSize = new Size(760, 440);
        StartPosition = FormStartPosition.CenterScreen;

        _banner.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var halo = new SolidBrush(Color.FromArgb(40, _dot));
            e.Graphics.FillEllipse(halo, 18, 18, 52, 52);
            using var dot = new SolidBrush(_dot);
            e.Graphics.FillEllipse(dot, 27, 27, 34, 34);
            using var line = new Pen(Color.FromArgb(225, 228, 232));
            e.Graphics.DrawLine(line, 0, _banner.Height - 1, _banner.Width, _banner.Height - 1);
        };
        _info.ForeColor = Gray;
        _banner.Controls.AddRange([_state, _since, _info]);

        _start.Click += async (_, _) => await RunAsync("iniciar", "Ligando a agenda…");
        _stop.Click += async (_, _) =>
        {
            if (MessageBox.Show(this, "Desligar a agenda?\n\nO app, os celulares, o WhatsApp e as câmeras param até você ligar de novo.",
                    "Desligar", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                await RunAsync("parar", "Desligando a agenda…");
        };
        _restart.Click += async (_, _) => await RunAsync("reiniciar", "Reiniciando a agenda…");
        var monitor = Btn("Monitor completo", 150);
        monitor.Click += (_, _) => Open($"http://localhost:{_settings.Port}/monitor");
        var agenda = Btn("Abrir a agenda", 130);
        agenda.Click += (_, _) => Open($"http://localhost:{_settings.Port}/");
        var logs = Btn("Pasta dos logs", 130);
        logs.Click += (_, _) => { if (Directory.Exists(_settings.Logs)) Open(_settings.Logs); };

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 58, Padding = new Padding(18, 12, 18, 0), WrapContents = false };
        buttons.Controls.AddRange([_start, _stop, _restart, new Label { Width = 18 }, monitor, agenda, logs]);

        var title = new Label
        {
            Dock = DockStyle.Top, Height = 30, Padding = new Padding(20, 8, 0, 0), Text = "Histórico: quando ligou, desligou ou caiu",
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
        };
        _list.Columns.Add("Quando", 150);
        _list.Columns.Add("O que aconteceu", 150);
        _list.Columns.Add("Detalhe", 420);
        var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 4, 18, 16) };
        listHost.Controls.Add(_list);
        listHost.Resize += (_, _) => _list.Columns[2].Width = Math.Max(200, _list.ClientSize.Width - _list.Columns[0].Width - _list.Columns[1].Width - 4);

        Controls.Add(listHost);
        Controls.Add(title);
        Controls.Add(_message);
        Controls.Add(buttons);
        Controls.Add(_banner);

        _timer.Tick += async (_, _) => await RefreshAsync();
        VisibleChanged += async (_, _) =>
        {
            if (Visible)
            {
                _timer.Start();
                await RefreshAsync();
            }
            else _timer.Stop();
        };
        FormClosing += (_, e) =>
        {
            // Fechar a janela só esconde: o ícone perto do relógio continua vigiando.
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
            }
        };
    }

    private static Button Btn(string text, int width = 118) => new()
    {
        Text = text, Width = width, Height = 36, Margin = new Padding(0, 0, 8, 0), FlatStyle = FlatStyle.System,
        Font = new Font("Segoe UI", 10f),
    };

    public void ShowAndFocus()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private async Task RunAsync(string action, string doing)
    {
        _busy = true;
        SetButtons(null);
        Say(doing, Blue);
        var error = await ServerService.RunAsync(action);
        _busy = false;
        if (error is null)
            Say(action switch { "parar" => "Agenda desligada.", "iniciar" => "Agenda ligada.", _ => "Agenda reiniciada." }, Green);
        else Say(error, Red);
        _lastHistoryKey = "";
        await RefreshAsync();
    }

    private void Say(string text, Color color)
    {
        _message.Text = text;
        _message.ForeColor = color;
    }

    /// <summary>Atualiza a situação, os botões e o histórico (a cada 3 s enquanto a janela está aberta).</summary>
    public async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            _settings.Reload();
            var service = ServerService.Status();
            JsonObject? api = null;
            try
            {
                api = await _http.GetFromJsonAsync<JsonObject>($"http://localhost:{_settings.Port}/api/monitor/status");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
            {
            }

            var history = ServerHistory.Read(_settings.Logs);
            Render(service, api, history);
            if (!_busy) SetButtons(service);
            RenderHistory(history);
            Loaded = true;
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void Render(ServiceControllerStatus? service, JsonObject? api, List<HistoryEntry> history)
    {
        var lastOn = history.FirstOrDefault(h => h.Event == "ligou");
        var lastOff = history.FirstOrDefault(h => h.Event is "desligou" or "caiu");
        DateTimeOffset? startedAt = api?["iniciadaEm"] is { } s && DateTimeOffset.TryParse((string?)s, out var st) ? st : lastOn?.At;

        string state, since;
        Color color;
        if (api is not null)
        {
            var status = (string?)api["status"];
            (state, color) = status switch
            {
                "ok" => ("LIGADA", Green),
                "atencao" => ("LIGADA, COM ATENÇÃO", Amber),
                _ => ("LIGADA, SEM BANCO DE DADOS", Red),
            };
            since = startedAt is { } at ? $"Ligada desde {at:dd/MM/yyyy 'às' HH:mm} ({Ago(at)})" : "Ligada";
            if (service is null) state += " (fora do serviço)";
            var backup = api["backup"] as JsonObject;
            var backupText = backup?["at"] is { } b && DateTimeOffset.TryParse((string?)b, out var bat)
                ? $"último backup {bat:dd/MM HH:mm}{((bool?)backup["ok"] == false ? " (falhou)" : "")}" : "sem backup ainda";
            _info.Text = $"Porta {_settings.Port} · versão {(string?)api["versao"]} · CPU {(double?)api["cpu"] ?? 0:0}% · " +
                         $"{(double?)api["memoriaMb"] ?? 0:0} MB · {(long?)api["aparelhos"] ?? 0} aparelho(s) conectado(s) · {backupText}";
        }
        else
        {
            (state, color, since) = service switch
            {
                null => ("NÃO INSTALADA", Gray, "O serviço da agenda não está instalado neste computador."),
                ServiceControllerStatus.Stopped => ("DESLIGADA", Red,
                    lastOff is not null ? $"Desligada desde {lastOff.At:dd/MM/yyyy 'às' HH:mm} ({Ago(lastOff.At)})" : "Desligada"),
                ServiceControllerStatus.StartPending => ("LIGANDO…", Blue, "O Windows está ligando a agenda."),
                ServiceControllerStatus.StopPending => ("DESLIGANDO…", Gray, "O Windows está desligando a agenda."),
                _ => ("SEM RESPOSTA", Red, startedAt is { } at && DateTimeOffset.Now - at < TimeSpan.FromMinutes(2)
                    ? "Acabou de ligar e ainda está preparando o banco. Aguarde um pouco."
                    : "O serviço está rodando mas não responde. Tente Reiniciar; se continuar, veja a pasta dos logs."),
            };
            _info.Text = $"Porta {_settings.Port} · logs em {_settings.Logs}";
        }

        _state.Text = state;
        _state.ForeColor = color;
        _since.Text = since;
        if (_dot != color)
        {
            _dot = color;
            _banner.Invalidate();
        }
    }

    private void SetButtons(ServiceControllerStatus? service)
    {
        _start.Enabled = service is ServiceControllerStatus.Stopped;
        _stop.Enabled = service is ServiceControllerStatus.Running;
        _restart.Enabled = service is ServiceControllerStatus.Running;
    }

    private void RenderHistory(List<HistoryEntry> history)
    {
        var key = history.Count == 0 ? "vazio" : $"{history.Count}|{history[0].At:O}|{DateTime.Now:yyyyMMddHHmm}";
        if (key == _lastHistoryKey) return;
        _lastHistoryKey = key;
        _list.BeginUpdate();
        _list.Items.Clear();
        for (var i = 0; i < history.Count; i++)
        {
            var h = history[i];
            var (label, color) = h.Event switch
            {
                "ligou" => ("● Ligou", Green),
                "desligou" => ("○ Desligou", Gray),
                "caiu" => ("✖ Caiu", Red),
                _ => (h.Event, Color.Black),
            };
            var detail = h.Detail;
            if (h.Event is "desligou" or "caiu")
            {
                // Quanto tempo ficou ligada: até o "ligou" anterior.
                var on = history.Skip(i + 1).FirstOrDefault(x => x.Event == "ligou");
                if (on is not null) detail = $"Ficou ligada {Duration(h.At - on.At)}. {detail}";
            }
            else if (h.Event == "ligou" && i == 0)
                detail = $"Ligada há {Duration(DateTimeOffset.Now - h.At)}. {detail}";
            var item = new ListViewItem([$"{h.At:dd/MM/yyyy HH:mm}", label, detail]) { ForeColor = color, UseItemStyleForSubItems = false };
            item.SubItems[1].ForeColor = color;
            item.SubItems[2].ForeColor = Color.FromArgb(60, 64, 70);
            _list.Items.Add(item);
        }
        if (history.Count == 0)
            _list.Items.Add(new ListViewItem(["", "", "Ainda sem histórico (a API anota a partir da versão com o painel)."]) { ForeColor = Gray });
        _list.EndUpdate();
    }

    private static string Ago(DateTimeOffset at) => $"há {Duration(DateTimeOffset.Now - at)}";

    internal static string Duration(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalMinutes < 1) return "menos de 1 min";
        if (t.TotalHours < 1) return $"{(int)t.TotalMinutes} min";
        if (t.TotalDays < 1) return $"{(int)t.TotalHours} h {t.Minutes} min";
        return $"{(int)t.TotalDays} dia(s) e {t.Hours} h";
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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _http.Dispose();
        }
        base.Dispose(disposing);
    }
}
