using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;

namespace Api.Monitoring;

public sealed record LogItem(DateTime At, string Level, string Category, string Message, string? Exception);

/// <summary>
/// Últimos avisos e erros da API (em memória, para o monitor) e, com <c>Logs:Pasta</c>, o log completo em arquivo por dia
/// (<c>api-AAAAMMDD.log</c>), apagando os arquivos mais velhos que <c>Logs:ManterDias</c>.
/// </summary>
public sealed class LogSink : IDisposable
{
    private readonly ConcurrentQueue<LogItem> _recent = new();
    private readonly Channel<string> _file = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task? _writer;
    private long _warnings, _errors;

    public LogSink(string? folder, int keepDays)
    {
        Folder = string.IsNullOrWhiteSpace(folder) ? null : folder;
        if (Folder is null) return;
        Directory.CreateDirectory(Folder);
        _writer = Task.Run(() => WriteLoopAsync(Folder, Math.Max(1, keepDays)));
    }

    public string? Folder { get; }
    public long Warnings => Interlocked.Read(ref _warnings);
    public long Errors => Interlocked.Read(ref _errors);
    public IReadOnlyList<LogItem> Recent() => _recent.Reverse().ToList();

    public void Write(LogLevel level, string category, string message, Exception? ex)
    {
        var now = DateTime.Now;
        if (level >= LogLevel.Warning)
        {
            if (level >= LogLevel.Error) Interlocked.Increment(ref _errors);
            else Interlocked.Increment(ref _warnings);
            _recent.Enqueue(new LogItem(now, Name(level), category, message, ex is null ? null : $"{ex.GetType().Name}: {ex.Message}"));
            while (_recent.Count > 200) _recent.TryDequeue(out _);
        }
        if (Folder is null) return;
        var sb = new StringBuilder();
        sb.Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(' ').Append(Name(level).PadRight(5)).Append(' ')
            .Append(category).Append(": ").Append(message);
        if (ex is not null) sb.AppendLine().Append(ex);
        _file.Writer.TryWrite(sb.ToString());
    }

    private static string Name(LogLevel l) => l switch
    {
        LogLevel.Trace => "TRACE",
        LogLevel.Debug => "DEBUG",
        LogLevel.Information => "INFO",
        LogLevel.Warning => "AVISO",
        LogLevel.Error => "ERRO",
        _ => "FATAL",
    };

    private async Task WriteLoopAsync(string folder, int keepDays)
    {
        var day = DateTime.MinValue;
        StreamWriter? w = null;
        try
        {
            await foreach (var line in _file.Reader.ReadAllAsync())
            {
                if (DateTime.Today != day)
                {
                    day = DateTime.Today;
                    if (w is not null) await w.DisposeAsync();
                    w = new StreamWriter(new FileStream(Path.Combine(folder, $"api-{day:yyyyMMdd}.log"), FileMode.Append, FileAccess.Write,
                        FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false)) { AutoFlush = true };
                    Prune(folder, keepDays);
                }
                await w!.WriteLineAsync(line);
            }
        }
        catch
        {
            // Sem disco ou sem permissão: o log em arquivo para, a API não.
        }
        finally
        {
            if (w is not null) await w.DisposeAsync();
        }
    }

    private static void Prune(string folder, int keepDays)
    {
        try
        {
            foreach (var f in new DirectoryInfo(folder).GetFiles("api-*.log").Where(f => f.LastWriteTime < DateTime.Now.AddDays(-keepDays)))
                f.Delete();
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        _file.Writer.TryComplete();
        try
        {
            _writer?.Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException)
        {
        }
    }
}

public sealed class LogSinkProvider(LogSink sink) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new Logger(sink, categoryName);
    public void Dispose() { }

    private sealed class Logger(LogSink sink, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            sink.Write(logLevel, category, formatter(state, exception), exception);
        }
    }
}
