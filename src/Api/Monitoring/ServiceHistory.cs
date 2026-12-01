using System.Globalization;
using System.Text;
using Microsoft.Extensions.Hosting.WindowsServices;

namespace Api.Monitoring;

/// <summary>Um registro do histórico: quando a API ligou, desligou ou caiu.</summary>
public sealed record HistoryEntry(DateTimeOffset At, string Event, string Detail);

/// <summary>
/// Histórico de quando a API ligou e desligou, em <c>historico.log</c> na pasta de logs (uma linha por evento, separada por
/// tabulação). O Windows 11 não registra mais no Visualizador de Eventos quando um serviço liga ou para, então a própria
/// API anota. Para saber se caiu (queda, falta de luz), grava a cada 30 s a hora em <c>historico.batida</c>: se ao ligar o
/// último evento era "ligou", a API não desligou normalmente e o horário da última batida é quando caiu.
/// O painel do Windows (<c>AgendaMonitor.exe</c>) lê esses arquivos direto, inclusive com a API parada.
/// </summary>
public sealed class ServiceHistory(IConfiguration config, IHostApplicationLifetime lifetime, ILogger<ServiceHistory> logger)
    : BackgroundService
{
    public const string FileName = "historico.log";
    public const string BeatFileName = "historico.batida";
    private const int MaxLines = 2000;
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly TimeSpan BeatInterval = TimeSpan.FromSeconds(30);

    private readonly string? _folder = config["Logs:Pasta"] is { Length: > 0 } f ? f : null;
    private readonly Lock _lock = new();

    public IReadOnlyList<HistoryEntry> Read(int max = 200) => _folder is null ? [] : ReadFile(Path.Combine(_folder, FileName), max);

    /// <summary>Lê o histórico (mais recente primeiro). Usado também pelo painel do Windows, com o mesmo formato.</summary>
    public static IReadOnlyList<HistoryEntry> ReadFile(string path, int max = 200)
    {
        try
        {
            if (!File.Exists(path)) return [];
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Utf8NoBom);
            var list = new List<HistoryEntry>();
            while (reader.ReadLine() is { } line)
                if (Parse(line) is { } e) list.Add(e);
            list.Reverse();
            return list.Take(max).ToList();
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static HistoryEntry? Parse(string line)
    {
        var parts = line.Split('\t');
        if (parts.Length < 2 || !DateTimeOffset.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return null;
        return new HistoryEntry(at, parts[1], parts.Length > 2 ? parts[2] : "");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_folder is null) return;
        try
        {
            Directory.CreateDirectory(_folder);
            var last = ReadFile(Path.Combine(_folder, FileName), 1).FirstOrDefault();
            if (last is { Event: "ligou" })
            {
                var beat = ReadBeat();
                Append(beat ?? last.At, "caiu",
                    "Parou sem desligar normalmente (queda da API, falta de luz ou computador desligado de repente). Horário aproximado.");
            }

            var windowsUp = DateTimeOffset.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
            var mode = WindowsServiceHelpers.IsWindowsService() ? "como serviço do Windows" : "fora do serviço (teste)";
            Append(DateTimeOffset.Now, "ligou",
                $"Versão {MonitorController.Version}, {mode}. Windows ligado desde {windowsUp:dd/MM HH:mm}.");
            WriteBeat();
            lifetime.ApplicationStopping.Register(() =>
            {
                Append(DateTimeOffset.Now, "desligou", "Desligou normalmente (pelo painel, pelo Windows ou ao desligar o computador).");
                TryDelete(Path.Combine(_folder, BeatFileName));
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Não consegui gravar o histórico de liga/desliga em {Folder}.", _folder);
            return;
        }

        using var timer = new PeriodicTimer(BeatInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken)) WriteBeat();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Append(DateTimeOffset at, string evt, string detail)
    {
        if (_folder is null) return;
        var path = Path.Combine(_folder, FileName);
        lock (_lock)
        {
            try
            {
                File.AppendAllText(path, $"{at.ToString("O", CultureInfo.InvariantCulture)}\t{evt}\t{detail}{Environment.NewLine}", Utf8NoBom);
                var lines = File.ReadAllLines(path, Utf8NoBom);
                if (lines.Length > MaxLines + 200) File.WriteAllLines(path, lines[^MaxLines..], Utf8NoBom);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Não consegui gravar o histórico de liga/desliga.");
            }
        }
    }

    private void WriteBeat()
    {
        try
        {
            File.WriteAllText(Path.Combine(_folder!, BeatFileName), DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private DateTimeOffset? ReadBeat()
    {
        try
        {
            var text = File.ReadAllText(Path.Combine(_folder!, BeatFileName)).Trim();
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
