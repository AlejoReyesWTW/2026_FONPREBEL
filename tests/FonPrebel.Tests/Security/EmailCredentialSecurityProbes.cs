using System.IO;
using System.Text;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Security;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Security;

/// <summary>
/// Sondas de regresión de seguridad de la credencial de correo (§2.10 y §2.9.3, spec 0.31). Usan
/// disparadores de SQLite para observar desde afuera qué operación llega a la base: eliminar es un UPDATE que
/// marca inactiva la fila —nunca un DELETE— y el secreto nunca queda en claro en los archivos de la base.
/// </summary>
public sealed class EmailCredentialSecurityProbes : IDisposable
{
    private const string StoredSecret = "contrasena-de-prueba";
    private const string NewSecret = "contrasena-nueva-de-prueba";
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private static readonly DateTime InitialUtc = new(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);

    private readonly TestDatabase _database = new();
    private readonly DpapiCredentialProvider _provider = new();

    public EmailCredentialSecurityProbes() => _database.Migrate();

    public void Dispose() => _database.Dispose();

    [Fact] // §2.9.3 r3: eliminar marca inactiva la fila y limpia el secreto; nunca borra la fila.
    public async Task Deleting_is_a_single_update_and_never_a_delete()
    {
        Seed(Account, StoredSecret);
        InstallWriteProbe();

        ConfigurationWriteResult result = await CreateService().DeleteAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(new[] { "UPDATE" }, ReadProbeLog());
        Assert.Single(ReadRows());
    }

    [Fact] // §2.10: eliminar deja la fila sin secreto; el contenido cifrado anterior ya no está en la base.
    public async Task Deleting_clears_the_encrypted_secret_of_the_active_row()
    {
        Seed(Account, StoredSecret);
        byte[] before = ReadActiveCipher();

        Assert.True((await CreateService().DeleteAsync()).Succeeded);

        EmailConfiguration row = Assert.Single(ReadRows());

        Assert.False(row.IsActive);
        Assert.Null(row.PasswordCipher);
        Assert.Null(row.PasswordUpdatedAtUtc);
        Assert.NotEmpty(before);
    }

    [Fact] // §2.10: ni el secreto anterior ni el nuevo aparecen en claro en los archivos de la base.
    public async Task Saving_and_replacing_store_no_plaintext_in_the_database()
    {
        Seed(Account, StoredSecret);

        EmailCredentialService service = CreateService();
        Assert.True((await service.SaveAsync(Account, NewSecret)).Succeeded);

        SqliteConnection.ClearAllPools();
        byte[] databaseBytes = ReadDatabaseDirectoryBytes();

        Assert.False(ContainsText(databaseBytes, StoredSecret));
        Assert.False(ContainsText(databaseBytes, NewSecret));
    }

    [Fact] // S3: cada operación crea su propio contexto desde la factoría; ninguno se comparte.
    public async Task Each_operation_creates_its_own_context()
    {
        Seed(Account, StoredSecret);
        CountingFactory factory = new(_database);
        EmailCredentialService service = new(
            new EmailSettingsStore(factory, _provider, NullLogger<EmailSettingsStore>.Instance),
            factory,
            _provider,
            NullLogger<EmailCredentialService>.Instance);

        await service.ReadActiveLoginAsync();
        await service.SaveAsync(Account, NewSecret);
        await service.DeleteAsync();

        Assert.True(factory.Created >= 3, $"Se esperaban al menos tres contextos propios y se crearon {factory.Created}.");
    }

    [Fact] // S23: el validador remoto está declarado pero no implementado ni registrado (protocolo pendiente).
    public void Remote_validator_has_no_implementation_and_is_not_registered()
    {
        Type validator = typeof(IEmailCredentialRemoteValidator);

        Assert.DoesNotContain(
            validator.Assembly.GetTypes(),
            type => type != validator && !type.IsInterface && !type.IsAbstract && validator.IsAssignableFrom(type));

        using TempDirectory temp = new();
        ServiceCollection services = new();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddFonPrebelDatabase(new AppPaths(temp.Path));
        services.AddFonPrebelConfiguration();
        services.AddFonPrebelSecurity();

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Null(provider.GetService<IEmailCredentialRemoteValidator>());
    }

    private EmailCredentialService CreateService() =>
        new(
            new EmailSettingsStore(_database.Factory, _provider, NullLogger<EmailSettingsStore>.Instance),
            _database.Factory,
            _provider,
            NullLogger<EmailCredentialService>.Instance);

    private void Seed(string account, string secret) =>
        SeedRaw(account, _provider.Protect(secret).Value!);

    private void SeedRaw(string account, byte[] cipher)
    {
        using AppDbContext context = _database.CreateContext();
        context.EmailConfigurations.Add(new EmailConfiguration
        {
            Account = account,
            PasswordCipher = cipher,
            IsActive = true,
            PasswordUpdatedAtUtc = InitialUtc,
            UpdatedAtUtc = InitialUtc,
        });
        context.SaveChanges();
    }

    private byte[] ReadActiveCipher()
    {
        using AppDbContext context = _database.CreateContext();

        return context.EmailConfigurations.AsNoTracking().Single(row => row.IsActive).PasswordCipher!;
    }

    private IReadOnlyList<EmailConfiguration> ReadRows()
    {
        using AppDbContext context = _database.CreateContext();

        return context.EmailConfigurations.AsNoTracking().ToList();
    }

    private void InstallWriteProbe()
    {
        ExecuteRaw("CREATE TABLE IF NOT EXISTS probe_log (op TEXT NOT NULL)");
        ExecuteRaw("CREATE TRIGGER IF NOT EXISTS probe_upd AFTER UPDATE ON EmailConfiguration BEGIN INSERT INTO probe_log VALUES ('UPDATE'); END");
        ExecuteRaw("CREATE TRIGGER IF NOT EXISTS probe_ins AFTER INSERT ON EmailConfiguration BEGIN INSERT INTO probe_log VALUES ('INSERT'); END");
        ExecuteRaw("CREATE TRIGGER IF NOT EXISTS probe_del AFTER DELETE ON EmailConfiguration BEGIN INSERT INTO probe_log VALUES ('DELETE'); END");
    }

    private void ExecuteRaw(string sql)
    {
        using SqliteConnection connection = new($"Data Source={_database.DatabasePath}");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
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

    private sealed class CountingFactory : IDbContextFactory<AppDbContext>
    {
        private readonly TestDatabase _database;

        public CountingFactory(TestDatabase database) => _database = database;

        public int Created { get; private set; }

        public AppDbContext CreateDbContext()
        {
            Created++;

            return _database.CreateContext();
        }
    }
}
