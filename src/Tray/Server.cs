using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Tray;

/// <summary>Porta e pastas do servidor instalado.</summary>
internal sealed class ServerSettings
{
    public const string ServiceName = "AgendaEstetica";
    private const string RegKey = @"SOFTWARE\AgendaEstetica";

    public ServerSettings(string apiDir, int? port, string? logs = null)
    {
        ApiDir = apiDir;
        _fixedPort = port;
        _fixedLogs = logs;
        Reload();
    }

    private readonly int? _fixedPort;
    private readonly string? _fixedLogs;
    public string ApiDir { get; }
    public int Port { get; private set; } = 5000;
    public string Logs { get; private set; } = DefaultData("logs");
    public string Backups { get; private set; } = DefaultData("backups");

    private static string DefaultData(string sub) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AgendaEstetica", sub);

    /// <summary>
    /// O registro do instalador (legível por todos) e, se der para ler, o appsettings.Production.json (fica só para
    /// administradores, por ter a senha do banco e a chave dos logins).
    /// </summary>
    public void Reload()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RegKey);
            if (int.TryParse(key?.GetValue("Porta") as string, out var p)) Port = p;
            if (key?.GetValue("PastaBackup") is string b && b.Length > 0) Backups = b;
            if (key?.GetValue("PastaLogs") is string l && l.Length > 0) Logs = l;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
        }

        try
        {
            var path = Path.Combine(ApiDir, "appsettings.Production.json");
            if (File.Exists(path))
            {
                var root = JsonNode.Parse(File.ReadAllText(path));
                var urls = (string?)root?["Urls"];
                if (urls is not null && int.TryParse(urls.Split(':').Last().Split(';')[0].TrimEnd('/'), out var port)) Port = port;
                if ((string?)root?["Logs"]?["Pasta"] is { Length: > 0 } logs) Logs = logs;
                if ((string?)root?["Backup"]?["Pasta"] is { Length: > 0 } backups) Backups = backups;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        if (_fixedPort is { } fp) Port = fp;
        if (_fixedLogs is not null) Logs = _fixedLogs;
    }
}

/// <summary>Um registro do histórico gravado pela API (historico.log): ligou, desligou ou caiu.</summary>
internal sealed record HistoryEntry(DateTimeOffset At, string Event, string Detail);

internal static class ServerHistory
{
    /// <summary>Histórico mais recente primeiro. Funciona com a API parada (lê o arquivo).</summary>
    public static List<HistoryEntry> Read(string logsFolder, int max = 300)
    {
        var list = new List<HistoryEntry>();
        try
        {
            var path = Path.Combine(logsFolder, "historico.log");
            if (!File.Exists(path)) return list;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                var parts = line.Split('\t');
                if (parts.Length >= 2 && DateTimeOffset.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
                    list.Add(new HistoryEntry(at, parts[1], parts.Length > 2 ? parts[2] : ""));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        list.Reverse();
        return list.Take(max).ToList();
    }
}

/// <summary>Liga, desliga e reinicia o serviço.</summary>
internal static class ServerService
{
    public static ServiceControllerStatus? Status()
    {
        try
        {
            using var sc = new ServiceController(ServerSettings.ServiceName);
            return sc.Status;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Executa a ação e espera o serviço chegar ao estado final. O instalador dá aos usuários do computador permissão de
    /// ligar e desligar o serviço; se mesmo assim o Windows negar (instalação antiga), pede administrador (aviso do UAC).
    /// Devolve a mensagem de erro, ou nulo se deu certo.
    /// </summary>
    public static Task<string?> RunAsync(string action) => Task.Run(() =>
    {
        try
        {
            using var sc = new ServiceController(ServerSettings.ServiceName);
            var wait = TimeSpan.FromSeconds(90);
            if (action is "parar" or "reiniciar")
            {
                sc.Refresh();
                if (sc.Status is not ServiceControllerStatus.Stopped)
                {
                    if (sc.Status is not ServiceControllerStatus.StopPending) sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, wait);
                }
            }
            if (action is "iniciar" or "reiniciar")
            {
                sc.Refresh();
                if (sc.Status is ServiceControllerStatus.Stopped) sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, wait);
            }
            return (string?)null;
        }
        catch (InvalidOperationException ex) when (ex.InnerException is Win32Exception { NativeErrorCode: 5 })
        {
            return Elevated(action);
        }
        catch (InvalidOperationException ex)
        {
            return ex.InnerException?.Message ?? ex.Message;
        }
        catch (System.ServiceProcess.TimeoutException)
        {
            return "O serviço demorou mais de 90 segundos para responder. Veja o log do dia.";
        }
    });

    private static string? Elevated(string action)
    {
        var cmd = action switch
        {
            "iniciar" => "Start-Service",
            "parar" => "Stop-Service -Force",
            _ => "Restart-Service -Force",
        };
        try
        {
            using var p = Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -WindowStyle Hidden -Command \"{cmd} -Name {ServerSettings.ServiceName}\"")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            p?.WaitForExit(120_000);
            return p is { HasExited: true, ExitCode: 0 } ? null : "O Windows não deixou mexer no serviço.";
        }
        catch (Win32Exception)
        {
            return "Cancelado: o Windows pediu a senha de administrador.";
        }
    }
}
