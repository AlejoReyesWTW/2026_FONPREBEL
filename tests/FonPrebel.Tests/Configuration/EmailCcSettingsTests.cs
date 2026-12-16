using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Config;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// §2.9.3 r7 y §2.30 r17 (spec 0.34, S81): la tarjeta «Correo y credenciales» gana el campo opcional
/// Copia (CC), admite una o varias direcciones separadas por <c>;</c> o <c>,</c>, valida cada dirección,
/// se guarda junto al correo activo sin tocar la cuenta ni la contraseña guardadas y se limpia al eliminar.
/// </summary>
public sealed class EmailCcSettingsTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "contrasena-de-prueba";
    private const string Copy = "copia.uno@ejemplo.test; copia.dos@ejemplo.test";

    private static readonly DateTime CheckedUtc = new(2026, 12, 2, 9, 30, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" ; , ")]
    public void An_empty_copy_is_valid_because_the_field_is_optional(string? value)
    {
        Assert.True(EmailSettingsValidation.ValidateCc(value).IsValid);
    }

    [Theory]
    [InlineData("copia@ejemplo.test")]
    [InlineData("copia.uno@ejemplo.test; copia.dos@ejemplo.test")]
    [InlineData("copia.uno@ejemplo.test, copia.dos@ejemplo.test")]
    [InlineData(" copia.uno@ejemplo.test ;copia.dos@ejemplo.test, copia.tres@ejemplo.test ")]
    public void One_or_more_addresses_separated_by_semicolon_or_comma_are_valid(string value)
    {
        Assert.True(EmailSettingsValidation.ValidateCc(value).IsValid);
    }

    [Theory]
    [InlineData("no-es-un-correo")]
    [InlineData("copia.uno@ejemplo.test; malo")]
    [InlineData("copia.uno@ejemplo.test, @malo")]
    [InlineData("copia.uno@ejemplo.test copia.dos@ejemplo.test")]
    public void A_written_copy_with_an_invalid_address_is_rejected_with_its_name(string value)
    {
        ValidationResult result = EmailSettingsValidation.ValidateCc(value);

        Assert.False(result.IsValid);
        Assert.Contains(EmailSettingsValidation.CcParameter, result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_copy_is_split_trimmed_and_ignores_empty_pieces()
    {
        Assert.Equal(
            new[] { "copia.uno@ejemplo.test", "copia.dos@ejemplo.test", "copia.tres@ejemplo.test" },
            EmailSettingsValidation.SplitCcAddresses(" copia.uno@ejemplo.test ;, copia.dos@ejemplo.test ,  copia.tres@ejemplo.test; "));
        Assert.Empty(EmailSettingsValidation.SplitCcAddresses(null));
        Assert.Empty(EmailSettingsValidation.SplitCcAddresses(" ; , "));
    }

    [Fact]
    public async Task The_card_offers_an_optional_read_only_copy_field()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        ValidatedFieldViewModel copy = context.Settings.Email.Cc;

        Assert.Equal("Copia (CC)", copy.Label);
        Assert.False(copy.IsRequired);
        Assert.True(copy.IsReadOnly);
        Assert.Equal(string.Empty, copy.Value);
    }

    [Fact]
    public async Task Saving_several_copy_addresses_round_trips_to_the_store_and_the_field()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        context.Settings.Email.Cc.Value = "  copia.uno@ejemplo.test ; copia.dos@ejemplo.test, copia.tres@ejemplo.test  ";
        await context.Settings.Email.Cc.PendingValidation;

        Assert.True(context.Settings.Email.Cc.IsValid);
        Assert.True(await context.Settings.SaveAsync());

        const string expected = "copia.uno@ejemplo.test ; copia.dos@ejemplo.test, copia.tres@ejemplo.test";
        EmailSettings stored = (await context.EmailStore.ReadAsync()).Value!;

        Assert.Equal(Account, stored.Account);
        Assert.Equal(expected, stored.Cc);
        Assert.Equal(Secret, stored.StoredPassword);
        Assert.Equal(expected, Assert.Single(ReadRows(context)).Cc);
        Assert.Equal(expected, context.Settings.Email.Cc.Value);
        Assert.True(context.Settings.Email.Cc.IsReadOnly);
        Assert.False(context.Settings.HasChanges);

        await context.Settings.LoadAsync();

        Assert.Equal(expected, context.Settings.Email.Cc.Value);
    }

    [Fact]
    public async Task Saving_an_empty_copy_is_allowed_and_stores_null()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        context.Settings.Email.Cc.Value = "   ";
        await context.Settings.Email.Cc.PendingValidation;

        Assert.True(context.Settings.Email.Cc.IsValid);
        Assert.True(await context.Settings.SaveAsync());

        Assert.Null((await context.EmailStore.ReadAsync()).Value!.Cc);
        Assert.Null(Assert.Single(ReadRows(context)).Cc);
        Assert.Equal(string.Empty, context.Settings.Email.Cc.Value);
    }

    [Fact]
    public async Task An_invalid_copy_blocks_the_save_with_its_warning_and_persists_nothing()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        context.Settings.Email.Cc.Value = "copia.uno@ejemplo.test; no-es-un-correo";
        await context.Settings.Email.Cc.PendingValidation;

        ValidatedFieldViewModel copy = context.Settings.Email.Cc;

        Assert.False(copy.IsValid);
        Assert.True(copy.IsBlocking);
        Assert.True(copy.ShowsWarning, "la copia es opcional: un valor inválido se marca en amarillo y nunca en rojo.");
        Assert.False(copy.ShowsError);
        Assert.Contains(EmailSettingsValidation.CcParameter, copy.Message, StringComparison.Ordinal);

        bool saved = await context.Settings.SaveAsync();

        Assert.False(saved);
        Assert.StartsWith(SettingsViewModel.SaveBlockedHeader, context.Settings.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(EmailSettingsValidation.CcParameter, context.Settings.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(EmailSettings.Empty, (await context.EmailStore.ReadAsync()).Value);
        Assert.Empty(ReadRows(context));
        Assert.Equal(0, context.WriteCount);
    }

    [Fact]
    public async Task Saving_the_copy_does_not_change_the_account_the_password_or_the_session_state()
    {
        using ConfigurationTestContext context = new();
        await context.SeedActiveEmailAsync(Account, Secret);
        Assert.True((await context.EmailStore.UpdateSessionStateAsync(EmailSessionState.ACTIVA, CheckedUtc)).Succeeded);
        await context.LoadAsync();

        EmailConfiguration before = Assert.Single(ReadRows(context));
        byte[] cipherBefore = before.PasswordCipher!.ToArray();
        DateTime? passwordUpdatedBefore = before.PasswordUpdatedAtUtc;

        context.Settings.Email.Cc.Value = Copy;
        await context.Settings.Email.Cc.PendingValidation;

        Assert.True(context.Settings.HasChanges);
        Assert.True(await context.Settings.SaveAsync());

        EmailConfiguration after = Assert.Single(ReadRows(context));

        Assert.Equal(before.Id, after.Id);
        Assert.Equal(Account, after.Account);
        Assert.True(cipherBefore.SequenceEqual(after.PasswordCipher!));
        Assert.Equal(passwordUpdatedBefore, after.PasswordUpdatedAtUtc);
        Assert.Equal(EmailSessionState.ACTIVA, after.SessionState);
        Assert.Equal(CheckedUtc, after.SessionCheckedAtUtc);
        Assert.Equal(Copy, after.Cc);
        Assert.Equal(1, (await context.EmailStore.CountAsync()).Value);
        Assert.Equal(Secret, context.Settings.Email.Password.Value);
        Assert.True(context.Settings.Email.Credentials.HasStoredPassword);
        Assert.False(context.Settings.HasChanges);
    }

    [Fact]
    public async Task An_invalid_copy_after_a_stored_copy_leaves_the_stored_copy_untouched()
    {
        using ConfigurationTestContext context = new();
        await context.SeedActiveEmailAsync(Account, Secret, Copy);
        await context.LoadAsync();

        context.Settings.Email.Cc.Value = "copia.uno@ejemplo.test; malo";
        await context.Settings.Email.Cc.PendingValidation;

        Assert.False(await context.Settings.SaveAsync());
        Assert.Equal(Copy, (await context.EmailStore.ReadAsync()).Value!.Cc);
        Assert.Equal(Copy, Assert.Single(ReadRows(context)).Cc);
        Assert.Equal("copia.uno@ejemplo.test; malo", context.Settings.Email.Cc.Value);
    }

    [Fact]
    public async Task Deleting_the_email_clears_the_copy_field_and_the_stored_copy()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        context.Settings.Email.Cc.Value = Copy;
        await context.Settings.Email.Cc.PendingValidation;
        Assert.True(await context.Settings.SaveAsync());
        context.ConfirmationDialog.Response = true;

        await context.Settings.DeleteEmailAsync();

        Assert.Equal(string.Empty, context.Settings.Email.Cc.Value);
        Assert.Equal(EmailSettings.Empty, (await context.EmailStore.ReadAsync()).Value);

        EmailConfiguration row = Assert.Single(ReadRows(context));

        Assert.False(row.IsActive);
        Assert.Null(row.Cc);
    }

    [Fact]
    public async Task The_store_writes_and_reads_the_copy_and_keeps_it_on_the_same_active_row()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        Assert.True((await store.WriteAsync(Account, Secret, Copy)).Succeeded);

        EmailSettings read = (await store.ReadAsync()).Value!;

        Assert.Equal(Account, read.Account);
        Assert.Equal(Copy, read.Cc);
        Assert.Equal(Secret, read.StoredPassword);
        Assert.Equal(Copy, Assert.Single(ReadRows(database)).Cc);
    }

    [Fact]
    public async Task The_store_clears_the_copy_when_the_same_account_is_saved_with_an_empty_copy()
    {
        using TestDatabase database = new();
        database.Migrate();
        EmailSettingsStore store = CreateStore(database);

        Assert.True((await store.WriteAsync(Account, Secret, Copy)).Succeeded);
        Assert.True((await store.UpdateSessionStateAsync(EmailSessionState.ACTIVA, CheckedUtc)).Succeeded);
        EmailConfiguration before = Assert.Single(ReadRows(database));

        Assert.True((await store.WriteAsync(Account, string.Empty, "   ")).Succeeded);

        EmailConfiguration after = Assert.Single(ReadRows(database));
        EmailSettings read = (await store.ReadAsync()).Value!;

        Assert.Equal(before.Id, after.Id);
        Assert.Null(after.Cc);
        Assert.Null(read.Cc);
        Assert.True(before.PasswordCipher!.SequenceEqual(after.PasswordCipher!));
        Assert.Equal(before.PasswordUpdatedAtUtc, after.PasswordUpdatedAtUtc);
        Assert.Equal(EmailSessionState.ACTIVA, read.SessionState);
        Assert.Equal(CheckedUtc, read.SessionCheckedAtUtc);
    }

    private static EmailSettingsStore CreateStore(TestDatabase database) =>
        new(
            database.Factory,
            new FonPrebel.Infrastructure.Security.DpapiCredentialProvider(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<EmailSettingsStore>.Instance);

    private static IReadOnlyList<EmailConfiguration> ReadRows(ConfigurationTestContext context)
    {
        using AppDbContext database = context.Database.CreateContext();

        return database.EmailConfigurations.AsNoTracking().ToList();
    }

    private static IReadOnlyList<EmailConfiguration> ReadRows(TestDatabase database)
    {
        using AppDbContext context = database.CreateContext();

        return context.EmailConfigurations.AsNoTracking().OrderBy(row => row.Id).ToList();
    }
}
