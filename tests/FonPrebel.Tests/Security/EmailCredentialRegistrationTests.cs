using System.IO;
using System.Text;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Security;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Serilog;
using Serilog.Extensions.Logging;

namespace FonPrebel.Tests.Security;

/// <summary>
/// §2.9.3 y §2.30 r5 (spec 0.31): la superficie de escritura de la credencial de correo —guardar la pareja
/// correo y contraseña, eliminar sin borrar la fila, contar los correos puestos y anotar el estado de la
/// sesión— delega en el almacén para que la regla de un solo correo activo y el cifrado DPAPI vivan en un
/// único lugar.
/// </summary>
public sealed class EmailCredentialRegistrationTests : IDisposable
{
    /// <summary>Una credencial de prueba evidentemente ficticia: nunca se usa una contraseña real.</summary>
    private const string StoredSecret = "contrasena-de-prueba";

    private const string NewSecret = "contrasena-nueva-de-prueba";

    private const string Account = "seguros.fonprebel@ejemplo.test";

    private const string OtherAccount = "otro.correo@ejemplo.test";

    private static readonly DateTime InitialUtc = new(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);

    private readonly TestDatabase _database = new();
    private readonly DpapiCredentialProvider _provider = new();

    public EmailCredentialRegistrationTests() => _database.Migrate();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Save_stores_the_pair_with_the_secret_encrypted()
    {
        EmailCredentialService service = CreateService();

        ConfigurationWriteResult result = await service.SaveAsync(Account, NewSecret);

        Assert.True(result.Succeeded);

        EmailConfiguration stored = Assert.Single(ReadRows());
        Assert.True(stored.IsActive);
        Assert.Equal(Account, stored.Account);
        Assert.NotNull(stored.PasswordCipher);
        Assert.NotEmpty(stored.PasswordCipher!);
        Assert.NotNull(stored.PasswordUpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, stored.PasswordUpdatedAtUtc!.Value.Kind);
        Assert.Equal(NewSecret, _provider.Unprotect(stored.PasswordCipher!).Value);
        Assert.Equal(EmailLoginOutcome.Ready, (await service.ReadActiveLoginAsync()).Outcome);
    }

    [Fact]
    public async Task Save_accepts_an_empty_password_and_leaves_the_row_without_a_secret()
    {
        EmailCredentialService service = CreateService();

        Assert.True((await service.SaveAsync(Account, string.Empty)).Succeeded);

        EmailConfiguration stored = Assert.Single(ReadRows());
        Assert.Null(stored.PasswordCipher);
        Assert.Null(stored.PasswordUpdatedAtUtc);
        Assert.Equal(EmailLoginOutcome.NotConfigured, (await service.ReadActiveLoginAsync()).Outcome);
    }

    [Fact]
    public async Task Save_with_a_new_account_leaves_the_previous_row_inactive_and_keeps_both()
    {
        EmailCredentialService service = CreateService();

        Assert.True((await service.SaveAsync(Account, StoredSecret)).Succeeded);

        // Sólo un INSERT y un UPDATE: la fila anterior no se borra, queda como antecedente.
        InstallWriteProbe();

        Assert.True((await service.SaveAsync(OtherAccount, NewSecret)).Succeeded);

        Assert.Equal(new[] { "INSERT", "UPDATE" }, ReadProbeLog().OrderBy(op => op, StringComparer.Ordinal).ToArray());

        IReadOnlyList<EmailConfiguration> rows = ReadRows();

        Assert.Equal(2, rows.Count);
        Assert.Equal(OtherAccount, Assert.Single(rows, row => row.IsActive).Account);
        Assert.Equal(Account, Assert.Single(rows, row => !row.IsActive).Account);
        Assert.Equal(2, (await service.CountAsync()).Value);
    }

    [Fact]
    public async Task Delete_marks_the_active_row_inactive_and_clears_the_secret_without_deleting_it()
    {
        EmailCredentialService service = CreateService();
        Assert.True((await service.SaveAsync(Account, StoredSecret)).Succeeded);

        InstallWriteProbe();

        Assert.True((await service.DeleteAsync()).Succeeded);

        Assert.Equal(new[] { "UPDATE" }, ReadProbeLog());

        EmailConfiguration row = Assert.Single(ReadRows());

        Assert.False(row.IsActive);
        Assert.Equal(Account, row.Account);
        Assert.Null(row.PasswordCipher);
        Assert.Null(row.PasswordUpdatedAtUtc);
        Assert.Equal(1, (await service.CountAsync()).Value);
    }

    [Fact]
    public async Task Update_session_state_records_the_estate_and_the_moment_on_the_active_row()
    {
        EmailCredentialService service = CreateService();
        Assert.True((await service.SaveAsync(Account, StoredSecret)).Succeeded);
        DateTime checkedUtc = new(2026, 12, 2, 10, 15, 0, DateTimeKind.Utc);

        Assert.True((await service.UpdateSessionStateAsync(EmailSessionState.CADUCADA, checkedUtc)).Succeeded);

        EmailConfiguration row = Assert.Single(ReadRows());

        Assert.Equal(EmailSessionState.CADUCADA, row.SessionState);
        Assert.Equal(checkedUtc, row.SessionCheckedAtUtc);
    }

    [Fact]
    public async Task Update_session_state_without_an_active_account_reports_it_and_writes_nothing()
    {
        EmailCredentialService service = CreateService();

        ConfigurationWriteResult result = await service.UpdateSessionStateAsync(EmailSessionState.ACTIVA, InitialUtc);

        Assert.False(result.Succeeded);
        Assert.Equal(ConfigurationStoreOutcome.InvalidValue, result.Outcome);
        Assert.Empty(ReadRows());
    }

    [Fact]
    public async Task Count_reports_how_many_accounts_have_been_set()
    {
        EmailCredentialService service = CreateService();

        Assert.Equal(0, (await service.CountAsync()).Value);

        await service.SaveAsync(Account, StoredSecret);
        await service.SaveAsync(OtherAccount, string.Empty);
        await service.DeleteAsync();

        Assert.Equal(2, (await service.CountAsync()).Value);
    }

    [Fact]
    public async Task The_write_side_is_logged_without_the_secret()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);

        using (Serilog.Core.Logger logger = FonPrebelLogging.CreateConfiguration(paths).CreateLogger())
        using (ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddSerilog(logger, dispose: false)))
        {
            EmailCredentialService service = new(
                new EmailSettingsStore(
                    _database.Factory,
                    _provider,
                    factory.CreateLogger<EmailSettingsStore>()),
                _database.Factory,
                _provider,
                factory.CreateLogger<EmailCredentialService>());

            await service.SaveAsync(Account, NewSecret);
            await service.DeleteAsync();
        }

        string log = File.ReadAllText(paths.ExecutionLogPath(today));

        Assert.DoesNotContain(NewSecret, log, StringComparison.Ordinal);
        Assert.Contains("correo", log, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Save_stores_no_plaintext_in_the_database_files()
    {
        Assert.True((await CreateService().SaveAsync(Account, NewSecret)).Succeeded);

        SqliteConnection.ClearAllPools();

        byte[] databaseBytes = ReadDatabaseDirectoryBytes();

        Assert.False(ContainsText(databaseBytes, NewSecret));
    }

    private EmailCredentialService CreateService(ILogger<EmailCredentialService>? logger = null) =>
        new(
            new EmailSettingsStore(_database.Factory, _provider, NullLogger<EmailSettingsStore>.Instance),
            _database.Factory,
            _provider,
            logger ?? NullLogger<EmailCredentialService>.Instance);

    private IReadOnlyList<EmailConfiguration> ReadRows()
    {
        using AppDbContext context = _database.CreateContext();

        return context.EmailConfigurations.AsNoTracking().OrderBy(row => row.Id).ToList();
    }

    /// <summary>Disparadores que registran cada escritura de la tabla: prueban qué operación llegó a la base.</summary>
    private void InstallWriteProbe()
    {
        ExecuteRaw("CREATE TABLE IF NOT EXISTS probe_log (op TEXT NOT NULL)");
        ExecuteRaw("CREATE TRIGGER IF NOT EXISTS probe_upd AFTER UPDATE ON EmailConfiguration BEGIN INSERT INTO probe_log VALUES ('UPDATE'); END");
        ExecuteRaw("CREATE TRIGGER IF NOT EXISTS probe_ins AFTER INSERT ON EmailConfiguration BEGIN INSERT INTO probe_log VALUES ('INSERT'); END");
        ExecuteRaw("CREATE TRIGGER IF NOT EXISTS probe_del AFTER DELETE ON EmailConfiguration BEGIN INSERT INTO probe_log VALUES ('DELETE'); END");
    }

    private IReadOnlyList<string> ReadProbeLog()
    {
        using SqliteConnection connection = new($"Data Source={_database.DatabasePath}");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT op FROM probe_log ORDER BY rowid";

        List<string> operations = new();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            operations.Add(reader.GetString(0));
        }

        return operations;
    }

    private void ExecuteRaw(string sql)
    {
        using SqliteConnection connection = new($"Data Source={_database.DatabasePath}");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private byte[] ReadDatabaseDirectoryBytes()
    {
        using MemoryStream buffer = new();
        foreach (string file in Directory.GetFiles(_database.Paths.DatabaseDirectory))
        {
            byte[] content = File.ReadAllBytes(file);
            buffer.Write(content, 0, content.Length);
        }

        return buffer.ToArray();
    }

    private static bool ContainsText(byte[] haystack, string text) =>
        ContainsSequence(haystack, Encoding.UTF8.GetBytes(text))
        || ContainsSequence(haystack, Encoding.Unicode.GetBytes(text));

    private static bool ContainsSequence(byte[] haystack, byte[] needle)
    {
        for (int start = 0; start <= haystack.Length - needle.Length; start++)
        {
            int offset = 0;
            while (offset < needle.Length && haystack[start + offset] == needle[offset])
            {
                offset++;
            }

            if (offset == needle.Length)
            {
                return true;
            }
        }

        return false;
    }
}
