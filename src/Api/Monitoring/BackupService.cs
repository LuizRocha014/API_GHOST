using System.Diagnostics;
using Infrastructure.Persistence;
using Microsoft.Data.SqlClient;

namespace Api.Monitoring;

public sealed class BackupOptions
{
    public const string SectionName = "Backup";

    /// <summary>Backup automático todo dia (o instalador liga).</summary>
    public bool Ativo { get; set; }

    /// <summary>Onde o SQL Server grava o .bak. Vazio = pasta padrão de backup da instância.</summary>
    public string Pasta { get; set; } = string.Empty;

    /// <summary>Segunda cópia (HD externo, OneDrive, Google Drive). Vazio = sem cópia.</summary>
    public string CopiarPara { get; set; } = string.Empty;

    public int ManterDias { get; set; } = 14;

    /// <summary>Hora do backup diário (HH:mm). Se o computador estava desligado, faz ao ligar.</summary>
    public string Hora { get; set; } = "02:30";
}

public sealed record BackupResult(DateTime At, bool Ok, string Reason, string? File, double? SizeMb, double Seconds, string? Error, string? Copy);

/// <summary>
/// Backup completo do banco com CHECKSUM, conferido (RESTORE VERIFYONLY), cópia opcional para uma segunda pasta e
/// retenção. Um de cada vez.
/// </summary>
public sealed class BackupService(IConfiguration configuration, ILogger<BackupService> logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly LinkedList<BackupResult> _history = new();

    public BackupOptions Options => configuration.GetSection(BackupOptions.SectionName).Get<BackupOptions>() ?? new BackupOptions();
    public bool Running => _gate.CurrentCount == 0;
    public BackupResult? Last => _history.Last?.Value;
    public IReadOnlyList<BackupResult> History => _history.Reverse().ToList();

    /// <summary>O backup mais recente na pasta (de antes de a API ligar, por exemplo).</summary>
    public (string File, DateTime At, double SizeMb)? Newest()
    {
        var o = Options;
        try
        {
            var db = new SqlConnectionStringBuilder(DatabaseConnection.Resolve(configuration)).InitialCatalog;
            foreach (var dir in new[] { o.Pasta, o.CopiarPara }.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d)))
            {
                var f = new DirectoryInfo(dir).GetFiles($"{db}-*.bak").OrderByDescending(f => f.LastWriteTime).FirstOrDefault();
                if (f is not null) return (f.FullName, f.LastWriteTime, f.Length / 1048576.0);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
        }
        return null;
    }

    public async Task<BackupResult> RunAsync(string reason, CancellationToken ct = default)
    {
        if (!await _gate.WaitAsync(0, ct))
            return new BackupResult(DateTime.Now, false, reason, null, null, 0, "Já há um backup em andamento.", null);
        var watch = Stopwatch.StartNew();
        string? file = null;
        try
        {
            var o = Options;
            var csb = new SqlConnectionStringBuilder(DatabaseConnection.Resolve(configuration));
            var database = csb.InitialCatalog;
            csb.InitialCatalog = "master";
            await using var conn = new SqlConnection(csb.ConnectionString);
            await conn.OpenAsync(ct);

            var folder = o.Pasta;
            if (string.IsNullOrWhiteSpace(folder))
                folder = (string)(await Scalar(conn, "SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(4000))", ct))!;
            try
            {
                Directory.CreateDirectory(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A pasta pode estar só no servidor do banco (SQL Server em outra máquina).
            }
            file = Path.Combine(folder, $"{database}-{DateTime.Now:yyyyMMdd-HHmmss}.bak");
            var name = (string)(await Scalar(conn, "SELECT QUOTENAME(@b)", ct, ("@b", database)))!;
            await Exec(conn, $"BACKUP DATABASE {name} TO DISK = @f WITH INIT, CHECKSUM, NAME = @n", ct,
                ("@f", file), ("@n", $"Agenda {DateTime.Now:yyyy-MM-dd HH:mm}"));
            await Exec(conn, "RESTORE VERIFYONLY FROM DISK = @f WITH CHECKSUM", ct, ("@f", file));

            double? size = null;
            try
            {
                size = new FileInfo(file).Length / 1048576.0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            string? copy = null;
            if (!string.IsNullOrWhiteSpace(o.CopiarPara))
            {
                try
                {
                    Directory.CreateDirectory(o.CopiarPara);
                    copy = Path.Combine(o.CopiarPara, Path.GetFileName(file));
                    File.Copy(file, copy, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    copy = null;
                    logger.LogWarning(ex, "Backup feito em {File}, mas a cópia para {Copy} falhou.", file, o.CopiarPara);
                }
            }
            Prune(folder, database, o.ManterDias);
            if (!string.IsNullOrWhiteSpace(o.CopiarPara)) Prune(o.CopiarPara, database, o.ManterDias);

            var r = new BackupResult(DateTime.Now, true, reason, file, size, watch.Elapsed.TotalSeconds, null, copy);
            logger.LogInformation("Backup conferido: {File} ({Size:N1} MB, {Seconds:N0} s){Copy}", file, size, r.Seconds,
                copy is null ? "" : $", cópia em {copy}");
            return Add(r);
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Backup do banco falhou.");
            return Add(new BackupResult(DateTime.Now, false, reason, file, null, watch.Elapsed.TotalSeconds, ex.Message, null));
        }
        finally
        {
            _gate.Release();
        }
    }

    private BackupResult Add(BackupResult r)
    {
        lock (_history)
        {
            _history.AddLast(r);
            while (_history.Count > 30) _history.RemoveFirst();
        }
        return r;
    }

    private void Prune(string folder, string database, int keepDays)
    {
        try
        {
            foreach (var f in new DirectoryInfo(folder).GetFiles($"{database}-*.bak")
                         .Where(f => f.LastWriteTime < DateTime.Now.AddDays(-Math.Max(1, keepDays))))
                f.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Não consegui apagar backups antigos em {Folder}.", folder);
        }
    }

    private static async Task<object?> Scalar(SqlConnection c, string sql, CancellationToken ct, params (string, object)[] p)
    {
        await using var cmd = Command(c, sql, p);
        return await cmd.ExecuteScalarAsync(ct);
    }

    private static async Task Exec(SqlConnection c, string sql, CancellationToken ct, params (string, object)[] p)
    {
        await using var cmd = Command(c, sql, p);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static SqlCommand Command(SqlConnection c, string sql, (string, object)[] p)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 0;
        foreach (var (k, v) in p) cmd.Parameters.AddWithValue(k, v);
        return cmd;
    }
}

/// <summary>Backup diário na hora configurada; se o computador estava desligado nessa hora, faz alguns minutos depois de ligar.</summary>
public sealed class BackupWorker(BackupService backup, ILogger<BackupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken);
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            do
            {
                var o = backup.Options;
                if (!o.Ativo) continue;
                if (!TimeOnly.TryParse(o.Hora, out var at)) at = new TimeOnly(2, 30);
                var now = DateTime.Now;
                var scheduled = DateTime.Today.Add(at.ToTimeSpan());
                if (scheduled > now) scheduled = scheduled.AddDays(-1);
                var last = backup.Last is { Ok: true } l ? l.At : backup.Newest()?.At;
                // Depois de uma falha, tenta de novo de hora em hora.
                var failedRecently = backup.Last is { Ok: false } f && f.At > now.AddHours(-1);
                if ((last is null || last < scheduled) && !failedRecently)
                    await backup.RunAsync("automático", stoppingToken);
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "O agendador de backup parou.");
        }
    }
}
