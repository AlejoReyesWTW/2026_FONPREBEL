using System.ComponentModel;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Security;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Config;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// §2.9.3 (spec 0.33, S72): la tarjeta «Correo y credenciales» tiene dos campos editables —Correo y
/// Contraseña—, acepta el vacío, valida el formato del correo cuando está escrito, muestra la contraseña
/// guardada enmascarada en su campo, deja un solo correo activo y elimina con confirmación marcando la fila
/// inactiva sin borrarla.
/// </summary>
public sealed class EmailCardSettingsTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string OtherAccount = "otro.correo@ejemplo.test";
    private const string Secret = "contrasena-de-prueba";

    [Fact]
    public async Task The_card_is_titled_correo_y_credenciales()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        Assert.Equal("Correo y credenciales", context.Settings.Email.Title);
    }

    /// <summary>
    /// §2.9.3 r5 y r7: la tarjeta tiene Correo, Contraseña y Copia (CC). El servidor, el puerto, la
    /// seguridad, el remitente y el tiempo de espera por envío se retiraron de la pantalla.
    /// </summary>
    [Fact]
    public async Task The_card_only_offers_the_account_the_password_and_the_copy()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        string[] labels = context.Settings.Email.Fields.Select(field => field.Label).ToArray();

        Assert.Equal(new[] { "Correo", "Contraseña", "Copia (CC)" }, labels);
        Assert.DoesNotContain(
            context.Settings.AllFields,
            field => field.Label.Contains("Servidor", StringComparison.OrdinalIgnoreCase)
                || field.Label.Contains("Puerto", StringComparison.OrdinalIgnoreCase)
                || field.Label.Contains("Seguridad", StringComparison.OrdinalIgnoreCase)
                || field.Label.Contains("Remitente", StringComparison.OrdinalIgnoreCase)
                || field.Label.Contains("espera", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>La clave del tiempo de espera sigue registrada aunque la pantalla ya no tenga su campo.</summary>
    [Fact]
    public async Task The_send_timeout_key_stays_registered_and_without_a_field()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        await context.FillAndSaveAsync();

        Assert.True(AppConfigurationKeys.IsRegistered(AppConfigurationKeys.SendTimeoutSeconds));
        Assert.Null((await context.ConfigurationStore.ReadIntAsync(AppConfigurationKeys.SendTimeoutSeconds)).Value);
    }

    [Theory]
    [InlineData("no-es-un-correo")]
    [InlineData("seguros@")]
    [InlineData("seguros@@ejemplo.test")]
    [InlineData("seguros ejemplo")]
    public async Task A_written_account_without_address_format_blocks_the_save_and_names_the_field(string value)
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();

        context.Settings.Email.Account.Value = value;
        await context.Settings.Email.Account.PendingValidation;

        ValidatedFieldViewModel account = context.Settings.Email.Account;

        Assert.False(account.IsValid);
        Assert.True(account.IsBlocking);
        Assert.True(account.ShowsWarning, "el correo es opcional: un valor inválido se marca en amarillo y nunca en rojo.");
        Assert.False(account.ShowsError);
        Assert.Contains(EmailSettingsValidation.AccountParameter, account.Message, StringComparison.Ordinal);

        bool saved = await context.Settings.SaveAsync();

        Assert.False(saved);
        Assert.StartsWith(SettingsViewModel.SaveBlockedHeader, context.Settings.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(EmailSettingsValidation.AccountParameter, context.Settings.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(EmailSettings.Empty, (await context.EmailStore.ReadAsync()).Value);
    }

    [Fact]
    public async Task An_empty_account_and_an_empty_password_are_saved_without_blocking()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        context.Settings.Email.Account.Value = string.Empty;
        context.Settings.Email.Password.Value = string.Empty;
        await WaitForValidationsAsync(context.Settings);

        Assert.True(context.Settings.Email.Account.IsValid);
        Assert.True(context.Settings.Email.Password.IsValid);
        Assert.False(context.Settings.Email.Account.IsBlocking);
        Assert.False(context.Settings.Email.Password.IsBlocking);

        Assert.True(await context.Settings.SaveAsync());
        Assert.Equal(EmailSettings.Empty, (await context.EmailStore.ReadAsync()).Value);
        Assert.False(context.Settings.Email.HasActiveEmail);
        Assert.False(context.Settings.HasActiveEmail);
    }

    /// <summary>
    /// §2.9.3 r6 (spec 0.33, S72): tras guardar, el campo conserva la contraseña guardada para mostrarla
    /// enmascarada, y al reabrir la configuración sigue ahí.
    /// </summary>
    [Fact]
    public async Task Saving_account_and_password_makes_the_email_active_and_keeps_it_masked_in_the_field()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();

        Assert.True(await context.Settings.SaveAsync());

        Assert.True(context.Settings.Email.HasActiveEmail);
        Assert.True(context.Settings.HasActiveEmail);
        Assert.Equal(Secret, context.Settings.Email.Password.Value);
        Assert.True(context.Settings.Email.Credentials.HasStoredPassword);

        // Al reabrir la configuración la contraseña guardada sigue en el campo, enmascarada por el PasswordBox.
        await context.Settings.LoadAsync();

        Assert.Equal(Account, context.Settings.Email.Account.Value);
        Assert.Equal(Secret, context.Settings.Email.Password.Value);
        Assert.True(context.Settings.Email.Credentials.HasStoredPassword);
        Assert.Equal(CredentialSettingsViewModel.StoredHint, context.Settings.Email.Credentials.Hint);
        Assert.True(context.Settings.Email.HasActiveEmail);
        Assert.False(context.Settings.HasChanges);

        EmailSettings stored = (await context.EmailStore.ReadAsync()).Value!;

        Assert.Equal(Account, stored.Account);
        Assert.True(stored.HasPassword);
    }

    /// <summary>§2.9.3 r6: con una contraseña cifrada guardada, al cargar queda en el campo Contraseña.</summary>
    [Fact]
    public async Task Loading_with_a_stored_password_shows_it_in_the_password_field()
    {
        using ConfigurationTestContext context = new();
        await context.SeedActiveEmailAsync(Account, Secret);

        await context.LoadAsync();

        Assert.Equal(Account, context.Settings.Email.Account.Value);
        Assert.Equal(Secret, context.Settings.Email.Password.Value);
        Assert.True(context.Settings.Email.Credentials.HasStoredPassword);
        Assert.Equal(CredentialSettingsViewModel.StoredHint, context.Settings.Email.Credentials.Hint);
        Assert.False(context.Settings.HasChanges);
    }

    /// <summary>§2.9.3 r6: sin contraseña guardada el campo Contraseña queda vacío.</summary>
    [Fact]
    public async Task Loading_without_a_stored_password_leaves_the_password_field_empty()
    {
        using ConfigurationTestContext context = new();
        await context.SeedActiveEmailAsync(Account);

        await context.LoadAsync();

        Assert.Equal(Account, context.Settings.Email.Account.Value);
        Assert.Equal(string.Empty, context.Settings.Email.Password.Value);
        Assert.False(context.Settings.Email.Credentials.HasStoredPassword);
    }

    /// <summary>
    /// S72: guardar sin tocar la contraseña precargada conserva el mismo secreto cifrado —no lo vuelve a
    /// cifrar ni cambia su fecha— y el campo sigue mostrándolo.
    /// </summary>
    [Fact]
    public async Task Saving_without_touching_the_prefilled_password_keeps_the_same_stored_secret()
    {
        using ConfigurationTestContext context = new();
        await context.SeedActiveEmailAsync(Account, Secret);
        await context.LoadAsync();

        EmailConfiguration before = Assert.Single(ReadRows(context));
        byte[] cipherBefore = before.PasswordCipher!.ToArray();
        DateTime? updatedBefore = before.PasswordUpdatedAtUtc;

        // Un cambio real en otra tarjeta habilita Guardar; la contraseña queda intacta.
        context.Settings.Output.Folder.Value = context.OutputFolder;
        Assert.True(await context.Settings.SaveAsync());

        EmailConfiguration after = Assert.Single(ReadRows(context));

        Assert.Equal(cipherBefore, after.PasswordCipher);
        Assert.Equal(updatedBefore, after.PasswordUpdatedAtUtc);
        Assert.Equal(Secret, context.Settings.Email.Password.Value);
        Assert.False(context.Settings.HasChanges);
    }

    /// <summary>S72: guardar una contraseña nueva reemplaza la guardada y el campo muestra la nueva.</summary>
    [Fact]
    public async Task Saving_a_new_password_replaces_the_stored_one()
    {
        const string newSecret = "contrasena-nueva-de-prueba";

        using ConfigurationTestContext context = new();
        await context.SeedActiveEmailAsync(Account, Secret);
        await context.LoadAsync();
        Assert.Equal(Secret, context.Settings.Email.Password.Value);

        context.Settings.Email.Password.Value = newSecret;
        await context.Settings.Email.Password.PendingValidation;

        Assert.True(context.Settings.HasChanges);
        Assert.True(await context.Settings.SaveAsync());

        EmailConfiguration row = Assert.Single(ReadRows(context));
        DpapiCredentialProvider provider = new();

        Assert.Equal(newSecret, provider.Unprotect(row.PasswordCipher!).Value);
        Assert.Equal(newSecret, context.Settings.Email.Password.Value);

        await context.Settings.LoadAsync();

        Assert.Equal(newSecret, context.Settings.Email.Password.Value);
        Assert.Equal(newSecret, (await context.CredentialService.ReadActiveLoginAsync()).Password);
    }

    [Fact]
    public async Task Saving_a_new_account_replaces_the_previous_one_and_keeps_a_single_active()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        Assert.True(await context.Settings.SaveAsync());

        context.Settings.Email.Account.Value = OtherAccount;
        await context.Settings.Email.Account.PendingValidation;
        Assert.True(await context.Settings.SaveAsync());

        EmailSettings stored = (await context.EmailStore.ReadAsync()).Value!;

        Assert.Equal(OtherAccount, stored.Account);
        Assert.Equal(2, (await context.EmailStore.CountAsync()).Value);
        Assert.Single(ReadRows(context), row => row.IsActive);
    }

    /// <summary>
    /// §2.9.3 r2 y r4: al vaciar la cuenta y guardar, el correo queda inactivo, la tarjeta muestra la leyenda
    /// y no queda ningún correo activo.
    /// </summary>
    [Fact]
    public async Task Clearing_the_account_deactivates_the_email_and_shows_the_legend()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        Assert.True(await context.Settings.SaveAsync());

        context.Settings.Email.Account.Value = string.Empty;
        await context.Settings.Email.Account.PendingValidation;
        Assert.True(await context.Settings.SaveAsync());

        Assert.Equal(EmailSettings.Empty, (await context.EmailStore.ReadAsync()).Value);
        Assert.False(context.Settings.Email.HasActiveEmail);
        Assert.False(context.Settings.HasActiveEmail);
        Assert.Equal("Para enviar correos, debe configurar un correo", EmailSettingsViewModel.MissingEmailLegend);
    }

    /// <summary>§2.9.3 r3: eliminar pregunta en un modal y, al confirmar, deja la fila inactiva y los campos vacíos.</summary>
    [Fact]
    public async Task Deleting_the_email_asks_for_confirmation_and_on_confirm_leaves_it_inactive_with_empty_fields()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        Assert.True(await context.Settings.SaveAsync());
        context.ConfirmationDialog.Response = true;

        await context.Settings.DeleteEmailAsync();

        Assert.Equal(1, context.ConfirmationDialog.RequestCount);
        Assert.Equal(SettingsViewModel.DeleteEmailTitle, context.ConfirmationDialog.LastTitle);
        Assert.Contains("inactivo", context.ConfirmationDialog.LastMessage, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(EmailSettings.Empty, (await context.EmailStore.ReadAsync()).Value);
        Assert.Equal(string.Empty, context.Settings.Email.Account.Value);
        Assert.Equal(string.Empty, context.Settings.Email.Password.Value);
        Assert.False(context.Settings.Email.Credentials.HasStoredPassword);
        Assert.False(context.Settings.Email.HasActiveEmail);
        Assert.False(context.Settings.CanSave);

        // No se borra la fila: queda inactiva, con su cuenta y sin el secreto.
        EmailConfiguration row = Assert.Single(ReadRows(context));

        Assert.False(row.IsActive);
        Assert.Equal(Account, row.Account);
        Assert.Null(row.PasswordCipher);
        Assert.Equal(1, (await context.EmailStore.CountAsync()).Value);
        Assert.Equal(SettingsViewModel.EmailDeletedMessage, context.Settings.StatusMessage);
    }

    [Fact]
    public async Task Cancelling_the_delete_changes_nothing()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        Assert.True(await context.Settings.SaveAsync());

        int writes = context.WriteCount;
        context.ConfirmationDialog.Response = false;

        await context.Settings.DeleteEmailAsync();

        Assert.Equal(1, context.ConfirmationDialog.RequestCount);
        Assert.Equal(writes, context.WriteCount);
        Assert.Equal(Account, context.Settings.Email.Account.Value);
        Assert.True(context.Settings.Email.HasActiveEmail);
        Assert.Equal(Account, (await context.EmailStore.ReadAsync()).Value!.Account);
        Assert.True(Assert.Single(ReadRows(context)).IsActive);
    }

    [Fact]
    public async Task The_screen_notifies_when_an_active_email_appears()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();

        List<string?> changed = new();
        ((INotifyPropertyChanged)context.Settings).PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        Assert.True(await context.Settings.SaveAsync());

        Assert.Contains(nameof(SettingsViewModel.HasActiveEmail), changed);
    }

    [Fact]
    public async Task The_session_state_saved_in_the_store_is_loaded_on_the_card()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        Assert.True(await context.Settings.SaveAsync());

        DateTime checkedUtc = new(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);
        Assert.True((await context.EmailStore.UpdateSessionStateAsync(EmailSessionState.ACTIVA, checkedUtc)).Succeeded);

        await context.Settings.LoadAsync();

        Assert.Equal(EmailSessionState.ACTIVA, context.Settings.Email.SessionState);
        Assert.Equal(checkedUtc, context.Settings.Email.SessionCheckedAtUtc);
    }

    private static IReadOnlyList<EmailConfiguration> ReadRows(ConfigurationTestContext context)
    {
        using AppDbContext database = context.Database.CreateContext();

        return database.EmailConfigurations.AsNoTracking().ToList();
    }

    private static async Task WaitForValidationsAsync(SettingsViewModel settings)
    {
        foreach (ValidatedFieldViewModel field in settings.AllFields)
        {
            await field.PendingValidation;
        }
    }
}
