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
/// §2.9.3 (spec 0.31): la tabla <c>EmailConfiguration</c> guarda una fila por cada correo que se haya puesto,
/// con un solo correo activo, y el almacén aplica la semántica de guardar, eliminar, contar y anotar el estado
/// de la sesión. Todas las pruebas corren contra una base SQLite real migrada.
/// </summary>
public sealed class EmailSettingsStoreTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string OtherAccount = "otro.correo@ejemplo.test";
    private const string Secret = "contrasena-de-prueba";
    private const string NewSecret = "contrasena-nueva-de-prueba";

    private static readonly DateTime CheckedUtc = new(2026, 12, 2, 9, 30, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Reading_without_a_row_returns_the_empty_settings()
    {
        using TestDatabase database = new();
        database.Migrate();

        ConfigurationReadResult<EmailSettings> result = await CreateStore(database).ReadAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(EmailSettings.Empty, result.Value);
        Assert.Null(result.Value?.Account);
        Assert.False(result.Value!.HasPassword);
    }

    [Fact]
    public async Task Writing_an_account_and_a_password_leaves_the_active_row_with_the_encrypted_secret()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        ConfigurationWriteResult written = await store.WriteAsync(Account, Secret);

        Assert.True(written.Succeeded);

        EmailSettings read = (await store.ReadAsync()).Value!;

        Assert.Equal(Account, read.Account);
        Assert.True(read.HasPassword);
        Assert.Null(read.SessionState);
        Assert.Null(read.SessionCheckedAtUtc);

        EmailConfiguration row = Assert.Single(ReadRows(database));

        Assert.True(row.IsActive);
        Assert.Equal(Account, row.Account);
        Assert.NotNull(row.PasswordCipher);
        Assert.False(row.PasswordCipher!.SequenceEqual(Encoding.UTF8.GetBytes(Secret)));
        Assert.NotNull(row.PasswordUpdatedAtUtc);
        Assert.Equal(Secret, new DpapiCredentialProvider().Unprotect(row.PasswordCipher).Value);
    }

    [Fact]
    public async Task The_password_is_never_stored_in_plain_text_in_the_database_files()
    {
        using TestDatabase database = new();
        database.Migrate();

        Assert.True((await CreateStore(database).WriteAsync(Account, Secret)).Succeeded);

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        Assert.False(ContainsText(ReadDatabaseDirectoryBytes(database), Secret));
    }

    [Fact]
    public async Task Writing_an_account_with_an_empty_password_leaves_the_row_without_a_secret()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        Assert.True((await store.WriteAsync(Account, string.Empty)).Succeeded);

        Assert.False((await store.ReadAsync()).Value!.HasPassword);
        Assert.Null(Assert.Single(ReadRows(database)).PasswordCipher);
        Assert.Null(Assert.Single(ReadRows(database)).PasswordUpdatedAtUtc);
    }

    [Fact]
    public async Task Writing_a_second_different_account_keeps_both_rows_and_only_the_new_one_active()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        Assert.True((await store.WriteAsync(Account, Secret)).Succeeded);
        Assert.True((await store.WriteAsync(OtherAccount, NewSecret)).Succeeded);

        EmailSettings read = (await store.ReadAsync()).Value!;

        Assert.Equal(OtherAccount, read.Account);
        Assert.True(read.HasPassword);
        Assert.Equal(2, (await store.CountAsync()).Value);

        IReadOnlyList<EmailConfiguration> rows = ReadRows(database);
        EmailConfiguration active = Assert.Single(rows, row => row.IsActive);

        Assert.Equal(OtherAccount, active.Account);
        Assert.Equal(Account, Assert.Single(rows, row => !row.IsActive).Account);
    }

    [Fact]
    public async Task Writing_the_same_account_updates_that_row_and_keeps_the_stored_password_when_it_comes_empty()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        Assert.True((await store.WriteAsync(Account, Secret)).Succeeded);
        EmailConfiguration before = Assert.Single(ReadRows(database));

        Assert.True((await store.WriteAsync(Account, string.Empty)).Succeeded);

        EmailConfiguration after = Assert.Single(ReadRows(database));

        Assert.Equal(before.Id, after.Id);
        Assert.Equal(Account, after.Account);
        Assert.True(before.PasswordCipher!.SequenceEqual(after.PasswordCipher!));
        Assert.Equal(before.PasswordUpdatedAtUtc, after.PasswordUpdatedAtUtc);
        Assert.True(after.UpdatedAtUtc >= before.UpdatedAtUtc);
        Assert.Equal(1, (await store.CountAsync()).Value);
    }

    [Fact]
    public async Task Writing_the_same_account_with_a_new_password_replaces_the_secret()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        Assert.True((await store.WriteAsync(Account, Secret)).Succeeded);
        byte[] before = Assert.Single(ReadRows(database)).PasswordCipher!;

        Assert.True((await store.WriteAsync(Account, NewSecret)).Succeeded);

        EmailConfiguration after = Assert.Single(ReadRows(database));

        Assert.False(before.SequenceEqual(after.PasswordCipher!));
        Assert.Equal(NewSecret, new DpapiCredentialProvider().Unprotect(after.PasswordCipher!).Value);
        Assert.Equal(1, (await store.CountAsync()).Value);
    }

    [Fact]
    public async Task Writing_an_empty_account_deactivates_the_active_row_and_clears_the_secret()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        Assert.True((await store.WriteAsync(Account, Secret)).Succeeded);
        Assert.True((await store.WriteAsync("   ", string.Empty)).Succeeded);

        Assert.Equal(EmailSettings.Empty, (await store.ReadAsync()).Value);

        EmailConfiguration row = Assert.Single(ReadRows(database));

        Assert.False(row.IsActive);
        Assert.Equal(Account, row.Account);
        Assert.Null(row.PasswordCipher);
        Assert.Null(row.PasswordUpdatedAtUtc);
        Assert.Equal(1, (await store.CountAsync()).Value);
    }

    [Fact]
    public async Task Deleting_marks_the_active_row_inactive_and_clears_the_secret_without_deleting_the_row()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        Assert.True((await store.WriteAsync(Account, Secret)).Succeeded);

        Assert.True((await store.DeleteAsync()).Succeeded);

        Assert.Equal(EmailSettings.Empty, (await store.ReadAsync()).Value);

        EmailConfiguration row = Assert.Single(ReadRows(database));

        Assert.False(row.IsActive);
        Assert.Equal(Account, row.Account);
        Assert.Null(row.PasswordCipher);
        Assert.Null(row.PasswordUpdatedAtUtc);
        Assert.Equal(1, (await store.CountAsync()).Value);
    }

    [Fact]
    public async Task Deleting_without_an_active_row_succeeds_and_creates_nothing()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        Assert.True((await store.DeleteAsync()).Succeeded);
        Assert.Empty(ReadRows(database));
    }

    [Fact]
    public async Task Counting_returns_how_many_accounts_have_been_set()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        Assert.Equal(0, (await store.CountAsync()).Value);

        await store.WriteAsync(Account, Secret);
        await store.WriteAsync(OtherAccount, string.Empty);

        Assert.Equal(2, (await store.CountAsync()).Value);

        await store.DeleteAsync();

        Assert.Equal(2, (await store.CountAsync()).Value);
    }

    [Fact]
    public async Task Updating_the_session_state_stores_the_text_and_the_moment_on_the_active_row()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        await store.WriteAsync(Account, Secret);

        Assert.True((await store.UpdateSessionStateAsync(EmailSessionState.CADUCADA, CheckedUtc)).Succeeded);

        EmailSettings read = (await store.ReadAsync()).Value!;

        Assert.Equal(EmailSessionState.CADUCADA, read.SessionState);
        Assert.Equal(CheckedUtc, read.SessionCheckedAtUtc);
        Assert.Equal("CADUCADA", ReadSessionStateText(database));

        Assert.True((await store.UpdateSessionStateAsync(EmailSessionState.ACTIVA, CheckedUtc)).Succeeded);
        Assert.Equal("ACTIVA", ReadSessionStateText(database));
    }

    [Fact]
    public async Task Updating_the_session_state_without_an_active_row_reports_it_and_writes_nothing()
    {
        using TestDatabase database = new();
        database.Migrate();

        ConfigurationWriteResult result = await CreateStore(database)
            .UpdateSessionStateAsync(EmailSessionState.ACTIVA, CheckedUtc);

        Assert.False(result.Succeeded);
        Assert.Equal(ConfigurationStoreOutcome.InvalidValue, result.Outcome);
        Assert.Empty(ReadRows(database));
    }

    /// <summary>
    /// §2.30 r5: el veredicto de sesión guardado era del secreto anterior. Al guardar la misma cuenta con una
    /// contraseña nueva la sesión queda sin comprobar hasta el próximo intento, que valida lo recién guardado.
    /// </summary>
    [Fact]
    public async Task Writing_the_same_account_with_a_new_password_clears_the_stored_session_verdict()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        Assert.True((await store.WriteAsync(Account, Secret)).Succeeded);
        Assert.True((await store.UpdateSessionStateAsync(EmailSessionState.CADUCADA, CheckedUtc)).Succeeded);

        Assert.True((await store.WriteAsync(Account, NewSecret)).Succeeded);

        EmailSettings read = (await store.ReadAsync()).Value!;

        Assert.Equal(Account, read.Account);
        Assert.True(read.HasPassword);
        Assert.Null(read.SessionState);
        Assert.Null(read.SessionCheckedAtUtc);
    }

    /// <summary>
    /// §2.9.3 r1: guardar la misma cuenta con la contraseña vacía conserva el secreto guardado y también el
    /// veredicto de sesión que ya se tenía.
    /// </summary>
    [Fact]
    public async Task Writing_the_same_account_with_an_empty_password_keeps_the_stored_session_verdict()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        Assert.True((await store.WriteAsync(Account, Secret)).Succeeded);
        Assert.True((await store.UpdateSessionStateAsync(EmailSessionState.ACTIVA, CheckedUtc)).Succeeded);

        Assert.True((await store.WriteAsync(Account, null)).Succeeded);

        EmailSettings read = (await store.ReadAsync()).Value!;

        Assert.Equal(EmailSessionState.ACTIVA, read.SessionState);
        Assert.Equal(CheckedUtc, read.SessionCheckedAtUtc);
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

    private static string? ReadSessionStateText(TestDatabase database)
    {
        using Microsoft.Data.Sqlite.SqliteConnection connection = new($"Data Source={database.DatabasePath}");
        connection.Open();
        using Microsoft.Data.Sqlite.SqliteCommand command = connection.CreateCommand();

        // Lectura directa del texto guardado: es la única forma de comprobar que la columna es TEXT con el
        // nombre del valor y sólo se usa desde las pruebas.
        command.CommandText = "SELECT \"SessionState\" FROM \"EmailConfiguration\" WHERE \"IsActive\" = 1 LIMIT 1;";

        return command.ExecuteScalar() as string;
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
}
