using System.Collections.Concurrent;
using System.Diagnostics;

namespace Api.Monitoring;

/// <summary>
/// Contadores das requisições da API para o monitor: total, erros, em andamento, tempo de resposta (amostra das últimas)
/// e por rota. As conexões de tempo real (long-poll de <c>/mudancas</c>) ficam à parte: são os aparelhos conectados e
/// não entram no tempo de resposta.
/// </summary>
public sealed class RequestMetrics
{
    private long _total, _client, _server, _active, _live;
    private readonly double[] _latencies = new double[1000];
    private int _latencyCount, _latencyNext;
    private readonly Lock _latencyLock = new();
    private readonly ConcurrentDictionary<string, RouteStats> _routes = new();

    public long Total => Interlocked.Read(ref _total);
    public long ClientErrors => Interlocked.Read(ref _client);
    public long ServerErrors => Interlocked.Read(ref _server);
    public long Active => Interlocked.Read(ref _active);

    /// <summary>Aparelhos esperando novidades agora (app aberto).</summary>
    public long LiveConnections => Interlocked.Read(ref _live);

    public sealed class RouteStats
    {
        public long Count;
        public long Errors;
        public double TotalMs;
        public double MaxMs;
    }

    public void Begin(bool live)
    {
        Interlocked.Increment(ref _active);
        if (live) Interlocked.Increment(ref _live);
    }

    public void End(bool live, string? route, int status, double ms)
    {
        Interlocked.Decrement(ref _active);
        if (live) Interlocked.Decrement(ref _live);
        Interlocked.Increment(ref _total);
        if (status >= 500) Interlocked.Increment(ref _server);
        else if (status >= 400 && status != 401 && status != 404) Interlocked.Increment(ref _client);
        if (live) return;

        lock (_latencyLock)
        {
            _latencies[_latencyNext] = ms;
            _latencyNext = (_latencyNext + 1) % _latencies.Length;
            if (_latencyCount < _latencies.Length) _latencyCount++;
        }
        if (route is null) return;
        var s = _routes.GetOrAdd(route, _ => new RouteStats());
        lock (s)
        {
            s.Count++;
            s.TotalMs += ms;
            if (ms > s.MaxMs) s.MaxMs = ms;
            if (status >= 500) s.Errors++;
        }
    }

    /// <summary>Tempo médio, mediana e p95 (ms) das últimas requisições.</summary>
    public (double Avg, double P50, double P95) Latency()
    {
        double[] copy;
        lock (_latencyLock) copy = _latencies.Take(_latencyCount).ToArray();
        if (copy.Length == 0) return (0, 0, 0);
        Array.Sort(copy);
        return (copy.Average(), copy[copy.Length / 2], copy[Math.Min(copy.Length - 1, (int)(copy.Length * 0.95))]);
    }

    public IEnumerable<(string Route, RouteStats Stats)> Routes() => _routes.Select(kv => (kv.Key, kv.Value));
}

public sealed class RequestMetricsMiddleware(RequestDelegate next, RequestMetrics metrics)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        // O próprio monitor e os arquivos do app web não contam.
        if (path.StartsWithSegments("/api/monitor") || !path.StartsWithSegments("/api"))
        {
            await next(context);
            return;
        }
        var live = path.Value?.EndsWith("/mudancas", StringComparison.OrdinalIgnoreCase) == true;
        var started = Stopwatch.GetTimestamp();
        metrics.Begin(live);
        try
        {
            await next(context);
        }
        finally
        {
            var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            metrics.End(live, route is null ? null : $"{context.Request.Method} /{route.TrimStart('/')}", context.Response.StatusCode,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }
}
