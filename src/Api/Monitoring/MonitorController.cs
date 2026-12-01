using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using Domain.Agenda;
using Domain.Entities;
using Infrastructure.Parking;
using Infrastructure.Persistence;
using Infrastructure.WhatsApp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Options;

namespace Api.Monitoring;

/// <summary>
/// Monitor do servidor: saúde, uso de CPU e memória da API e da máquina, requisições, banco, serviços de fundo, backup e
/// últimos erros. Neste computador (localhost) abre sem login; de outro aparelho, só com o login do dono.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/monitor")]
public sealed class MonitorController(
    SystemSampler sampler, RequestMetrics requests, LogSink logs, BackupService backup, HealthProbe health, ServiceHistory history,
    IConfiguration configuration, IWebHostEnvironment env, IServiceScopeFactory scopes) : ControllerBase
{
    private static readonly SemaphoreSlim DbInfoGate = new(1, 1);
    private static (DateTime At, object Info)? _dbInfo;
    private static (DateTime At, object? Info)? _business;

    public static string Version =>
        typeof(MonitorController).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "?";

    /// <summary>Resumo para o ícone da bandeja e verificações externas (sem dado de cliente).</summary>
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        var h = await health.CheckAsync(ct);
        var s = sampler.Last;
        return Ok(new
        {
            status = h.Status,
            banco = h.Database ? "ok" : "fora",
            versao = Version,
            iniciadaEm = sampler.StartedAt,
            ligadaHaSegundos = (int)(DateTime.Now - sampler.StartedAt).TotalSeconds,
            cpu = s?.CpuApi,
            memoriaMb = s?.MemoryMb,
            aparelhos = requests.LiveConnections,
            erros = logs.Errors,
            backup = backup.Last is { } b ? new { b.At, b.Ok } : null,
        });
    }

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] int minutos = 15, CancellationToken ct = default)
    {
        if (Denied() is { } denied) return denied;
        var p = Process.GetCurrentProcess();
        var (avg, p50, p95) = requests.Latency();
        var mem = SystemSampler.MachineMemory();
        var h = await health.CheckAsync(ct);
        var whatsApp = configuration.GetSection(WhatsAppOptions.SectionName).Get<WhatsAppOptions>() ?? new WhatsAppOptions();
        var parking = configuration.GetSection(ParkingOptions.SectionName).Get<ParkingOptions>() ?? new ParkingOptions();
        var o = backup.Options;
        var newest = backup.Newest();

        return Ok(new
        {
            agora = DateTime.Now,
            api = new
            {
                versao = Version,
                ambiente = env.EnvironmentName,
                servicoWindows = WindowsServiceHelpers.IsWindowsService(),
                iniciadaEm = sampler.StartedAt,
                ligadaHaSegundos = (int)(DateTime.Now - sampler.StartedAt).TotalSeconds,
                pid = Environment.ProcessId,
                dotnet = RuntimeInformation.FrameworkDescription,
                sistema = RuntimeInformation.OSDescription,
                maquina = Environment.MachineName,
                pasta = AppContext.BaseDirectory,
                enderecos = Addresses(),
                memoriaMb = p.WorkingSet64 / 1048576.0,
                memoriaPrivadaMb = p.PrivateMemorySize64 / 1048576.0,
                gcHeapMb = GC.GetGCMemoryInfo().HeapSizeBytes / 1048576.0,
                gcColetas = new[] { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) },
                gcPausaMs = GC.GetTotalPauseDuration().TotalMilliseconds,
                threads = p.Threads.Count,
                handles = p.HandleCount,
                threadPool = new { threads = ThreadPool.ThreadCount, naFila = ThreadPool.PendingWorkItemCount },
                cpu = sampler.Last?.CpuApi,
            },
            maquina = new
            {
                nucleos = Environment.ProcessorCount,
                cpu = sampler.Last?.CpuMachine,
                memoriaTotalMb = mem.TotalMb,
                memoriaLivreMb = mem.FreeMb,
                memoriaUso = mem.UsedPercent,
                discos = Disks(o),
                ligadaHaSegundos = Environment.TickCount64 / 1000,
            },
            requisicoes = new
            {
                total = requests.Total,
                erros4xx = requests.ClientErrors,
                erros5xx = requests.ServerErrors,
                emAndamento = requests.Active,
                aparelhosConectados = requests.LiveConnections,
                mediaMs = avg,
                medianaMs = p50,
                p95Ms = p95,
                rotas = requests.Routes()
                    .OrderByDescending(r => r.Stats.Count).Take(12)
                    .Select(r => new { rota = r.Route, total = r.Stats.Count, erros = r.Stats.Errors, mediaMs = r.Stats.TotalMs / Math.Max(1, r.Stats.Count), maxMs = r.Stats.MaxMs }),
                lentas = requests.Routes()
                    .Where(r => r.Stats.Count >= 3)
                    .OrderByDescending(r => r.Stats.TotalMs / r.Stats.Count).Take(5)
                    .Select(r => new { rota = r.Route, total = r.Stats.Count, mediaMs = r.Stats.TotalMs / r.Stats.Count, maxMs = r.Stats.MaxMs }),
            },
            historico = sampler.History(Math.Clamp(minutos, 1, 30)),
            saude = new { h.Status, h.Database, h.Error },
            banco = await DbInfoAsync(ct),
            servicos = new
            {
                whatsApp = new { modo = whatsApp.IsCloud ? "Cloud API" : "Simulado (log)", numeros = whatsApp.Numbers.Count, assinatura = whatsApp.AppSecret.Length > 0 },
                fila = new { pendentes = h.QueuePending, falhas24h = h.QueueFailed24h, maisAntigaSegundos = h.OldestPendingSeconds },
                lembretes = new { falhas24h = h.RemindersFailed24h },
                leituraDePlaca = parking.PlateRecognizerToken.Length > 0,
            },
            negocio = await BusinessAsync(ct),
            backup = new
            {
                ativo = o.Ativo,
                o.Pasta,
                o.CopiarPara,
                o.Hora,
                o.ManterDias,
                emAndamento = backup.Running,
                ultimo = backup.Last,
                maisRecente = newest is { } n ? new { arquivo = n.File, em = n.At, tamanhoMb = n.SizeMb } : null,
                historico = backup.History.Take(10),
            },
            logs = new { avisos = logs.Warnings, erros = logs.Errors, pasta = logs.Folder, recentes = logs.Recent().Take(40) },
        });
    }

    /// <summary>Quando a API ligou, desligou ou caiu (mais recente primeiro).</summary>
    [HttpGet("historico")]
    public IActionResult History([FromQuery] int max = 100)
    {
        if (Denied() is { } denied) return denied;
        return Ok(history.Read(Math.Clamp(max, 1, 2000)).Select(e => new { quando = e.At, evento = e.Event, detalhe = e.Detail }));
    }

    [HttpGet("logs")]
    public IActionResult Logs()
    {
        if (Denied() is { } denied) return denied;
        return Ok(logs.Recent());
    }

    /// <summary>Arquivo de log de um dia (AAAAMMDD; vazio = hoje).</summary>
    [HttpGet("log-arquivo")]
    public IActionResult LogFile([FromQuery] string? dia = null)
    {
        if (Denied() is { } denied) return denied;
        if (logs.Folder is null) return NotFound(new { mensagem = "O log em arquivo está desligado (Logs:Pasta)." });
        var day = string.IsNullOrWhiteSpace(dia) ? DateTime.Today.ToString("yyyyMMdd") : dia;
        if (day.Length != 8 || !day.All(char.IsDigit)) return BadRequest(new { mensagem = "Dia no formato AAAAMMDD." });
        var path = Path.Combine(logs.Folder, $"api-{day}.log");
        if (!System.IO.File.Exists(path)) return NotFound(new { mensagem = "Não há log desse dia." });
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return File(stream, "text/plain; charset=utf-8", Path.GetFileName(path));
    }

    /// <summary>Faz um backup agora.</summary>
    [HttpPost("backup")]
    public async Task<IActionResult> Backup(CancellationToken ct)
    {
        if (Denied() is { } denied) return denied;
        var r = await backup.RunAsync("manual", ct);
        return r.Ok ? Ok(r) : StatusCode(StatusCodes.Status500InternalServerError, r);
    }

    /// <summary>Neste computador, sem login; de fora, só o dono.</summary>
    private IActionResult? Denied()
    {
        var ip = HttpContext.Connection.RemoteIpAddress;
        var forwarded = Request.Headers.ContainsKey("X-Forwarded-For");
        if (ip is not null && IPAddress.IsLoopback(ip) && !forwarded) return null;
        if (User.Identity?.IsAuthenticated != true) return Unauthorized(new { mensagem = "Entre com o login do dono para ver o monitor." });
        return User.IsInRole(UserRoles.Owner) ? null : StatusCode(StatusCodes.Status403Forbidden, new { mensagem = "Só o dono vê o monitor." });
    }

    private object Addresses()
    {
        var urls = (configuration["Urls"] ?? configuration["ASPNETCORE_URLS"] ?? "http://localhost:5000").Split(';', StringSplitOptions.RemoveEmptyEntries);
        var port = urls.Select(u => Uri.TryCreate(u.Replace("*", "localhost").Replace("+", "localhost"), UriKind.Absolute, out var x) ? x.Port : 0)
            .FirstOrDefault(x => x > 0);
        var ips = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254."))
            .Select(a => $"http://{a.Address}:{port}")
            .Distinct()
            .ToList();
        return new { local = $"http://localhost:{port}", rede = ips, porta = port };
    }

    private object Disks(BackupOptions o)
    {
        var roots = new[] { AppContext.BaseDirectory, logs.Folder, o.Pasta, o.CopiarPara }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => Path.GetPathRoot(Path.GetFullPath(p!)))
            .Where(r => !string.IsNullOrEmpty(r))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var list = new List<object>();
        foreach (var r in roots)
        {
            try
            {
                var d = new DriveInfo(r!);
                if (d.IsReady) list.Add(new { unidade = d.Name, totalGb = d.TotalSize / 1073741824.0, livreGb = d.AvailableFreeSpace / 1073741824.0 });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }
        }
        return list;
    }

    /// <summary>Servidor, versão, tamanho e tempo de resposta do banco (guardado por 15 s).</summary>
    private async Task<object> DbInfoAsync(CancellationToken ct)
    {
        if (_dbInfo is { } c && DateTime.Now - c.At < TimeSpan.FromSeconds(15)) return c.Info;
        await DbInfoGate.WaitAsync(ct);
        try
        {
            if (_dbInfo is { } c2 && DateTime.Now - c2.At < TimeSpan.FromSeconds(15)) return c2.Info;
            object info;
            try
            {
                var csb = new SqlConnectionStringBuilder(DatabaseConnection.Resolve(configuration));
                var watch = Stopwatch.StartNew();
                await using var conn = new SqlConnection(csb.ConnectionString);
                await conn.OpenAsync(ct);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(50)), CAST(SERVERPROPERTY('Edition') AS nvarchar(100)),
                           @@SERVERNAME, DB_NAME(),
                           (SELECT SUM(CAST(size AS bigint)) * 8 / 1024.0 FROM sys.database_files WHERE type = 0),
                           (SELECT SUM(CAST(size AS bigint)) * 8 / 1024.0 FROM sys.database_files WHERE type = 1)
                    """;
                await using var r = await cmd.ExecuteReaderAsync(ct);
                await r.ReadAsync(ct);
                var ms = watch.Elapsed.TotalMilliseconds;
                info = new
                {
                    conectado = true,
                    servidor = r.GetString(2),
                    banco = r.GetString(3),
                    versao = r.GetString(0),
                    edicao = r.GetString(1),
                    dadosMb = r.IsDBNull(4) ? 0 : Convert.ToDouble(r.GetValue(4)),
                    logMb = r.IsDBNull(5) ? 0 : Convert.ToDouble(r.GetValue(5)),
                    respostaMs = ms,
                    autenticacao = csb.IntegratedSecurity ? "Windows" : $"login {csb.UserID}",
                    // SQL Server Express tem limite de 10 GB por banco.
                    limiteGb = r.GetString(1).Contains("Express", StringComparison.OrdinalIgnoreCase) ? 10 : (int?)null,
                };
            }
            catch (Exception ex) when (ex is SqlException or InvalidOperationException)
            {
                info = new { conectado = false, erro = ex.Message };
            }
            _dbInfo = (DateTime.Now, info);
            return info;
        }
        finally
        {
            DbInfoGate.Release();
        }
    }

    private async Task<object?> BusinessAsync(CancellationToken ct)
    {
        if (_business is { } c && DateTime.Now - c.At < TimeSpan.FromSeconds(10)) return c.Info;
        var info = await QueryBusinessAsync(ct);
        _business = (DateTime.Now, info);
        return info;
    }

    private async Task<object?> QueryBusinessAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var today = DateTime.Today;
            return new
            {
                filiais = await db.Branches.CountAsync(b => b.Active, ct),
                usuarios = await db.Users.CountAsync(u => u.Active, ct),
                clientes = await db.AgendaClients.CountAsync(ct),
                agendamentosHoje = await db.AgendaBookings.CountAsync(b => b.Date == today && b.Status != BookingStatuses.Canceled, ct),
                ticketsAbertos = await db.ParkingTickets.CountAsync(t => t.Status == TicketStatuses.Open, ct),
                cameras = await db.ParkingCameras.CountAsync(c => c.Active, ct),
                camerasComErro = await db.ParkingCameras.CountAsync(c => c.Active && c.LastError != null && c.LastError != "", ct),
            };
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            return null;
        }
    }
}
