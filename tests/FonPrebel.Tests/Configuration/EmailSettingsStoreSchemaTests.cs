using System.IO;
using System.Text;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Serilog;
using Serilog.Core;
using Serilog.Extensions.Logging;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// §2.9.3 r4 y r5 (spec 0.31): el esquema real de <c>EmailConfiguration</c> sobre una base SQLite migrada
/// —una fila por cada correo puesto, un solo correo activo garantizado por el índice único filtrado y sin el
/// CHECK de fila única—, los fallos tipados ante una base inaccesible y la ausencia de secretos en la bitácora.
/// </summary>
public sealed class EmailSettingsStoreSchemaTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "contrasena-de-prueba";
    private const string NewSecret = "contrasena-nueva-de-prueba";

    private static readonly DateTime CheckedUtc = new(2026, 12, 2, 9, 30, 0, DateTimeKind.Utc);

    /// <summary>
    /// §2.9.3 r4: la tabla admite dos filas —una por cada correo que se haya puesto— y rechaza dos activas.
    /// Es la regla que antes cubría el CHECK de fila única: ahora la garantiza el índice único filtrado
    /// <c>WHERE "IsActive" = 1</c> sobre una base SQLite migrada de verdad.
    /// </summary>
    [Fact]
    public async Task Two_rows_can_be_inserted_and_a_second_active_row_is_rejected()
    {
        using TestDatabase database = new();
        database.Migrate();

        using (AppDbContext context = database.CreateContext())
        {
            context.EmailConfigurations.Add(NewRow("uno@ejemplo.test", isActive: false));
            context.EmailConfigurations.Add(NewRow("dos@ejemplo.test", isActive: true));
            context.SaveChanges();
        }

        using (AppDbContext context = database.CreateContext())
        {
            context.EmailConfigurations.Add(NewRow("tres@ejemplo.test", isActive: true));

            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        }

        IReadOnlyList<EmailConfiguration> rows = ReadRows(database);

        Assert.Equal(2, rows.Count);
        Assert.Single(rows, row => row.IsActive);
    }

    /// <summary>
    /// §2.9.3 r7 (spec 0.34, S81): la migración agrega la columna opcional <c>Cc</c> a <c>EmailConfiguration</c>
    /// y el valor se guarda como texto en la fila activa.
    /// </summary>
    [Fact]
    public async Task The_migrated_table_has_the_optional_Cc_column_and_stores_the_copy()
    {
        using TestDatabase database = new();
        database.Migrate();

        using (AppDbContext context = database.CreateContext())
        {
            context.EmailConfigurations.Add(new EmailConfiguration
            {
                Account = "con.copia@ejemplo.test",
                Cc = "copia.uno@ejemplo.test; copia.dos@ejemplo.test",
                IsActive = true,
                UpdatedAtUtc = CheckedUtc,
            });
            await context.SaveChangesAsync();
        }

        using Microsoft.Data.Sqlite.SqliteConnection connection = new($"Data Source={database.DatabasePath}");
        connection.Open();
        using Microsoft.Data.Sqlite.SqliteCommand command = connection.CreateCommand();

        // Lectura directa de la columna: comprueba que la migración la creó con su nombre real.
        command.CommandText = "SELECT \"Cc\" FROM \"EmailConfiguration\" WHERE \"IsActive\" = 1 LIMIT 1;";

        Assert.Equal("copia.uno@ejemplo.test; copia.dos@ejemplo.test", command.ExecuteScalar() as string);
    }

    [Fact]
    public async Task Ids_are_self_generated_so_each_account_gets_its_own_row()
    {
        using TestDatabase database = new();
        database.Migrate();

        using (AppDbContext context = database.CreateContext())
        {
            context.EmailConfigurations.Add(NewRow("uno@ejemplo.test", isActive: false));
            context.EmailConfigurations.Add(NewRow("dos@ejemplo.test", isActive: false));
            context.SaveChanges();
        }

        IReadOnlyList<EmailConfiguration> rows = ReadRows(database);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.True(row.Id > 0));
        Assert.NotEqual(rows[0].Id, rows[1].Id);
    }

    [Fact]
    public async Task An_inaccessible_database_returns_typed_failures()
    {
        EmailSettingsStore store = new(
            new ThrowingContextFactory(),
            new DpapiCredentialProvider(),
            NullLogger<EmailSettingsStore>.Instance);

        Assert.Equal(ConfigurationStoreOutcome.StorageUnavailable, (await store.ReadAsync()).Outcome);
        Assert.Equal(ConfigurationStoreOutcome.StorageUnavailable, (await store.WriteAsync(Account, Secret)).Outcome);
        Assert.Equal(ConfigurationStoreOutcome.StorageUnavailable, (await store.DeleteAsync()).Outcome);
        Assert.Equal(ConfigurationStoreOutcome.StorageUnavailable, (await store.CountAsync()).Outcome);
        Assert.Equal(
            ConfigurationStoreOutcome.StorageUnavailable,
            (await store.UpdateSessionStateAsync(EmailSessionState.ACTIVA, CheckedUtc)).Outcome);
    }

    [Fact]
    public async Task No_log_line_contains_the_password()
    {
        using TestDatabase database = new();
        database.Migrate();

        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);

        using (Logger logger = FonPrebelLogging.CreateConfiguration(paths).CreateLogger())
        using (ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddSerilog(logger, dispose: false)))
        {
            EmailSettingsStore store = new(
                database.Factory,
                new DpapiCredentialProvider(),
                factory.CreateLogger<EmailSettingsStore>());

            await store.WriteAsync(Account, Secret);
            await store.WriteAsync(Account, NewSecret);
            await store.DeleteAsync();
        }

        string log = File.ReadAllText(paths.ExecutionLogPath(today));

        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
        Assert.DoesNotContain(NewSecret, log, StringComparison.Ordinal);
        Assert.Contains("correo", log, StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] ReadDatabaseDirectoryBytes(TestDatabase database)
    {
        using MemoryStream buffer = new();
        foreach (string file in Directory.GetFiles(database.Paths.DatabaseDirectory))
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

    private static EmailConfiguration NewRow(string account, bool isActive) => new()
    {
        Account = account,
        IsActive = isActive,
        UpdatedAtUtc = CheckedUtc,
    };

    private static EmailSettingsStore CreateStore(TestDatabase database) =>
        new(database.Factory, new DpapiCredentialProvider(), NullLogger<EmailSettingsStore>.Instance);

    private static IReadOnlyList<EmailConfiguration> ReadRows(TestDatabase database)
    {
        using AppDbContext context = database.CreateContext();

        return context.EmailConfigurations.AsNoTracking().OrderBy(row => row.Id).ToList();
    }
}
