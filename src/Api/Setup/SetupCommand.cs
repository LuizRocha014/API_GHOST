using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Application;
using Application.Abstractions;
using Application.Auth;
using Infrastructure;
using Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Api.Setup;

/// <summary>
/// Comandos usados pelo instalador (rodam como administrador, antes de o serviço ligar):
/// <list type="bullet">
/// <item><c>Api.exe instalar --arquivo &lt;respostas.json&gt;</c>: grava o appsettings.Production.json, cria o banco (migrações),
/// a empresa, a filial e o dono, e dá ao serviço do Windows acesso ao banco. O arquivo de respostas é apagado ao ler (tem senha).</item>
/// <item><c>Api.exe desinstalar [--apagar-banco]</c>: tira o acesso do serviço e, se pedido, apaga o banco.</item>
/// </list>
/// Pode rodar de novo (atualização): mantém a chave dos logins, o WhatsApp e os usuários que já existem.
/// </summary>
public static class SetupCommand
{
    public const string SettingsFile = "appsettings.Production.json";

    public static bool Handles(string[] args) => args.Length > 0 && args[0] is "instalar" or "desinstalar";

    public sealed class Answers
    {
        public string Servidor { get; set; } = @"localhost\SQLEXPRESS";
        public string Banco { get; set; } = "AgendaEstetica";

        /// <summary>Vazio = autenticação do Windows.</summary>
        public string UsuarioSql { get; set; } = string.Empty;
        public string SenhaSql { get; set; } = string.Empty;

        /// <summary>Conta do serviço do Windows que precisa de acesso ao banco (ex.: NT SERVICE\AgendaEstetica).</summary>
        public string ContaServico { get; set; } = @"NT SERVICE\AgendaEstetica";
        public string Empresa { get; set; } = "Minha estética";
        public string Filial { get; set; } = "Matriz";
        public string NomeDono { get; set; } = "Administrador";
        public string Login { get; set; } = "admin";
        public string Senha { get; set; } = string.Empty;
        public int Porta { get; set; } = 5000;
        public string PastaDados { get; set; } = string.Empty;
        public string BackupPasta { get; set; } = string.Empty;
        public string BackupCopia { get; set; } = string.Empty;
        public int BackupDias { get; set; } = 14;
        public string BackupHora { get; set; } = "02:30";
    }

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            return args[0] == "instalar" ? await InstallAsync(args) : await UninstallAsync(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERRO: {ex.Message}");
            Console.WriteLine("RESULTADO=ERRO");
            return 1;
        }
    }

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 ? args.ElementAtOrDefault(i + 1) : null;
    }

    private static async Task<int> InstallAsync(string[] args)
    {
        var file = Arg(args, "--arquivo") ?? throw new InvalidOperationException("Uso: instalar --arquivo <respostas.json>");
        Answers a;
        try
        {
            a = JsonSerializer.Deserialize<Answers>(await File.ReadAllTextAsync(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidOperationException("Arquivo de respostas vazio.");
        }
        finally
        {
            File.Delete(file);
        }

        var dir = AppContext.BaseDirectory;
        var settingsPath = Path.Combine(dir, SettingsFile);
        var update = File.Exists(settingsPath);
        Step($"{(update ? "Atualizando" : "Gravando")} a configuração ({SettingsFile})");
        var connectionString = ConnectionString(a, a.Banco);
        WriteSettings(settingsPath, a, connectionString);

        Step($"Conectando ao SQL Server {a.Servidor}");
        await WaitServerAsync(a);

        Step($"Criando ou atualizando o banco {a.Banco}");
        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(dir, "appsettings.json"), optional: true)
            .AddJsonFile(settingsPath, optional: false)
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddApplication();
        services.AddInfrastructure(config);
        await using var provider = services.BuildServiceProvider();
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
            await db.Database.MigrateAsync();
            var hadUsers = await db.Users.AnyAsync();
            await DbInitializer.SeedAsync(db, hasher, new SeedOptions(false, a.Empresa, a.Filial, ForceSeedPasswordChange: false));

            // O login digitado no instalador sempre funciona: banco novo = o dono semeado vira esse login; banco que já
            // existia (reinstalação) = troca a senha desse login ou cria um dono novo com ele.
            var login = a.Login.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(login))
            {
                if (PasswordPolicy.Problem(a.Senha, login) is { } problem) throw new InvalidOperationException($"Senha do dono: {problem}");
                var owner = await db.Users.FirstOrDefaultAsync(u => u.Username == login);
                if (owner is null && !hadUsers) owner = await db.Users.FirstAsync();
                if (owner is null)
                {
                    owner = new Domain.Entities.User { Id = Guid.NewGuid(), CreatedAt = DateTime.UtcNow, Role = Domain.Entities.UserRoles.Owner };
                    db.Users.Add(owner);
                    Step($"O banco já tinha usuários: criando o dono '{login}'");
                }
                else Step(hadUsers ? $"O banco já tinha usuários: senha de '{login}' atualizada" : $"Criando o dono '{login}' e a filial '{a.Filial}'");
                owner.Username = login;
                owner.Name = string.IsNullOrWhiteSpace(a.NomeDono) ? "Dono" : a.NomeDono.Trim();
                owner.Email ??= string.Empty;
                owner.PasswordHash = hasher.Hash(a.Senha);
                owner.Role = Domain.Entities.UserRoles.Owner;
                owner.MustChangePassword = false;
                owner.FailedLogins = 0;
                owner.LockedUntil = null;
                owner.Active = true;
                owner.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
        }

        if (string.IsNullOrWhiteSpace(a.UsuarioSql) && !string.IsNullOrWhiteSpace(a.ContaServico))
        {
            Step($"Dando ao serviço ({a.ContaServico}) acesso ao banco");
            await GrantAsync(a);
        }

        Console.WriteLine("RESULTADO=OK");
        return 0;
    }

    private static async Task<int> UninstallAsync(string[] args)
    {
        var settingsPath = Path.Combine(AppContext.BaseDirectory, SettingsFile);
        if (!File.Exists(settingsPath))
        {
            Console.WriteLine("Sem configuração: nada a fazer no banco.");
            Console.WriteLine("RESULTADO=OK");
            return 0;
        }
        var config = new ConfigurationBuilder().AddJsonFile(settingsPath).Build();
        var csb = new SqlConnectionStringBuilder(DatabaseConnection.Resolve(config));
        var database = csb.InitialCatalog;
        var account = Arg(args, "--conta") ?? @"NT SERVICE\AgendaEstetica";
        csb.InitialCatalog = "master";
        await using var conn = new SqlConnection(csb.ConnectionString);
        await conn.OpenAsync();
        if (args.Contains("--apagar-banco"))
        {
            Step($"Apagando o banco {database}");
            await Exec(conn, $"""
                IF DB_ID(@db) IS NOT NULL
                BEGIN
                  DECLARE @q nvarchar(300) = QUOTENAME(@db);
                  EXEC(N'ALTER DATABASE ' + @q + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + @q);
                END
                """, ("@db", database));
        }
        Step($"Tirando o acesso de {account}");
        await Exec(conn, """
            IF SUSER_ID(@acc) IS NOT NULL
            BEGIN
              -- EXEC(...) só aceita variáveis e textos: os nomes já entram escapados.
              DECLARE @q nvarchar(300) = QUOTENAME(@acc), @d nvarchar(300) = QUOTENAME(@db), @lit nvarchar(300) = QUOTENAME(@acc, '''');
              IF DB_ID(@db) IS NOT NULL
                EXEC(N'USE ' + @d + N'; IF USER_ID(' + @lit + N') IS NOT NULL DROP USER ' + @q);
              EXEC(N'DROP LOGIN ' + @q);
            END
            """, ("@acc", account), ("@db", database));
        Console.WriteLine("RESULTADO=OK");
        return 0;
    }

    private static string ConnectionString(Answers a, string database)
    {
        var b = new SqlConnectionStringBuilder
        {
            DataSource = a.Servidor,
            InitialCatalog = database,
            TrustServerCertificate = true,
            MultipleActiveResultSets = true,
            ConnectTimeout = 30,
            ApplicationName = "AgendaEstetica",
        };
        if (string.IsNullOrWhiteSpace(a.UsuarioSql)) b.IntegratedSecurity = true;
        else
        {
            b.UserID = a.UsuarioSql;
            b.Password = a.SenhaSql;
        }
        return b.ConnectionString;
    }

    private static void WriteSettings(string path, Answers a, string connectionString)
    {
        var root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? [] : [];
        JsonObject Section(string name) => root[name] as JsonObject ?? (JsonObject)(root[name] = new JsonObject());

        root["Urls"] = $"http://*:{a.Porta}";
        Section("Database")["Target"] = "Express";
        Section("ConnectionStrings")["Express"] = connectionString;
        var jwt = Section("Jwt");
        if (string.IsNullOrWhiteSpace((string?)jwt["Key"])) jwt["Key"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        Section("Https")["Redirect"] = false;
        Section("Web")["Path"] = "web";
        var data = string.IsNullOrWhiteSpace(a.PastaDados)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AgendaEstetica")
            : a.PastaDados;
        var logs = Section("Logs");
        logs["Pasta"] = Path.Combine(data, "logs");
        logs["ManterDias"] ??= 30;
        var seed = Section("Seed");
        seed["DemoData"] = false;
        seed["Empresa"] = a.Empresa;
        seed["Filial"] = a.Filial;
        var backup = Section("Backup");
        backup["Ativo"] = true;
        backup["Pasta"] = string.IsNullOrWhiteSpace(a.BackupPasta) ? Path.Combine(data, "backups") : a.BackupPasta;
        backup["CopiarPara"] = a.BackupCopia ?? string.Empty;
        backup["ManterDias"] = a.BackupDias <= 0 ? 14 : a.BackupDias;
        backup["Hora"] = string.IsNullOrWhiteSpace(a.BackupHora) ? "02:30" : a.BackupHora;
        Section("Cors")["AllowAnyOrigin"] = false;

        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static async Task WaitServerAsync(Answers a)
    {
        var csb = new SqlConnectionStringBuilder(ConnectionString(a, "master")) { ConnectTimeout = 5 };
        Exception? last = null;
        for (var i = 0; i < 24; i++)
        {
            try
            {
                await using var c = new SqlConnection(csb.ConnectionString);
                await c.OpenAsync();
                return;
            }
            catch (SqlException ex)
            {
                last = ex;
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        }
        throw new InvalidOperationException($"Não consegui conectar ao SQL Server {a.Servidor}: {last?.Message}");
    }

    /// <summary>
    /// O serviço roda numa conta virtual (NT SERVICE\...) sem senha: ela vira login do SQL Server, dono do banco e pode
    /// conferir backups (dbcreator). A pasta de backup recebe permissão no instalador.
    /// </summary>
    private static async Task GrantAsync(Answers a)
    {
        await using var conn = new SqlConnection(ConnectionString(a, "master"));
        await conn.OpenAsync();
        await Exec(conn, """
            -- EXEC(...) só aceita variáveis e textos: os nomes já entram escapados.
            DECLARE @q nvarchar(300) = QUOTENAME(@acc), @d nvarchar(300) = QUOTENAME(@db), @lit nvarchar(300) = QUOTENAME(@acc, '''');
            IF SUSER_ID(@acc) IS NULL EXEC(N'CREATE LOGIN ' + @q + N' FROM WINDOWS WITH DEFAULT_DATABASE = ' + @d);
            EXEC(N'ALTER SERVER ROLE dbcreator ADD MEMBER ' + @q);
            EXEC(N'USE ' + @d + N'; IF USER_ID(' + @lit + N') IS NULL CREATE USER ' + @q + N' FOR LOGIN ' + @q + N'; ALTER ROLE db_owner ADD MEMBER ' + @q);
            """, ("@acc", a.ContaServico), ("@db", a.Banco));
    }

    private static async Task Exec(SqlConnection conn, string sql, params (string, object)[] p)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 300;
        foreach (var (k, v) in p) cmd.Parameters.AddWithValue(k, v);
        await cmd.ExecuteNonQueryAsync();
    }

    private static void Step(string text) => Console.WriteLine($"> {text}");
}
