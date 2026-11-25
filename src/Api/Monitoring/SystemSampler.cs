using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Api.Monitoring;

/// <summary>Um ponto do gráfico do monitor.</summary>
public sealed record Sample(
    DateTime At, double CpuApi, double CpuMachine, double MemoryMb, double GcHeapMb, double MachineMemoryPercent, int Threads,
    double RequestsPerMinute, long Active, long Live, long ServerErrors);

/// <summary>
/// A cada 2 segundos mede a API (CPU, memória, GC, threads) e a máquina (CPU e memória totais) e guarda 30 minutos de
/// histórico para os gráficos do monitor.
/// </summary>
public sealed class SystemSampler(RequestMetrics requests) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    private const int MaxSamples = 900;

    private readonly LinkedList<Sample> _history = new();
    private readonly Lock _lock = new();
    private readonly Process _process = Process.GetCurrentProcess();
    private TimeSpan _lastCpu;
    private DateTime _lastAt;
    private (ulong Idle, ulong Total) _lastSystem;
    private long _lastTotal, _lastServer;

    public DateTime StartedAt { get; } = DateTime.Now;

    public Sample? Last
    {
        get
        {
            lock (_lock) return _history.Last?.Value;
        }
    }

    public IReadOnlyList<Sample> History(int minutes)
    {
        var from = DateTime.Now.AddMinutes(-minutes);
        lock (_lock) return _history.Where(s => s.At >= from).ToList();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _process.Refresh();
        _lastCpu = _process.TotalProcessorTime;
        _lastAt = DateTime.UtcNow;
        _lastSystem = SystemTimes();
        _lastTotal = requests.Total;
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    Take();
                }
                catch (Exception) when (!stoppingToken.IsCancellationRequested)
                {
                    // Medida é extra: nunca derruba a API.
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Take()
    {
        _process.Refresh();
        var now = DateTime.UtcNow;
        var cpu = _process.TotalProcessorTime;
        var elapsed = (now - _lastAt).TotalMilliseconds;
        var cpuApi = elapsed <= 0 ? 0 : (cpu - _lastCpu).TotalMilliseconds / (elapsed * Environment.ProcessorCount) * 100;
        _lastCpu = cpu;
        _lastAt = now;

        var sys = SystemTimes();
        var dTotal = sys.Total - _lastSystem.Total;
        var cpuMachine = dTotal == 0 ? 0 : (1 - (double)(sys.Idle - _lastSystem.Idle) / dTotal) * 100;
        _lastSystem = sys;

        var total = requests.Total;
        var server = requests.ServerErrors;
        var perMinute = (total - _lastTotal) * (60.0 / Interval.TotalSeconds);
        _lastTotal = total;

        var s = new Sample(DateTime.Now, Math.Clamp(cpuApi, 0, 100), Math.Clamp(cpuMachine, 0, 100), _process.WorkingSet64 / 1048576.0,
            GC.GetGCMemoryInfo().HeapSizeBytes / 1048576.0, MachineMemory().UsedPercent, _process.Threads.Count, perMinute,
            requests.Active, requests.LiveConnections, server - _lastServer);
        _lastServer = server;
        lock (_lock)
        {
            _history.AddLast(s);
            while (_history.Count > MaxSamples) _history.RemoveFirst();
        }
    }

    /// <summary>Memória da máquina (MB) e quanto está em uso.</summary>
    public static (double TotalMb, double FreeMb, double UsedPercent) MachineMemory()
    {
        if (!OperatingSystem.IsWindows()) return (0, 0, 0);
        var m = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref m)) return (0, 0, 0);
        return (m.TotalPhys / 1048576.0, m.AvailPhys / 1048576.0, m.MemoryLoad);
    }

    private static (ulong Idle, ulong Total) SystemTimes()
    {
        if (!OperatingSystem.IsWindows() || !GetSystemTimes(out var idle, out var kernel, out var user)) return (0, 0);
        // O tempo de kernel já inclui o ocioso.
        return (idle, kernel + user);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    public override void Dispose()
    {
        _process.Dispose();
        base.Dispose();
    }
}
