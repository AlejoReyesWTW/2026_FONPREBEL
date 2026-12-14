using FonPrebel.Presentation.ViewModels.Config;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// §2.9.3 r1 y r6 (spec 0.31): la mitad de credenciales de la tarjeta «Correo y credenciales» nunca precarga
/// ni muestra la contraseña guardada; el campo se edita con el lápiz como los demás, avisa cuando hay una
/// contraseña guardada y se vacía al eliminar el correo. La interfaz anterior —contraseña anterior, nueva y
/// confirmación— se retiró en la versión 0.31 (S67).
/// </summary>
public sealed class CredentialSettingsViewModelTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "contrasena-de-prueba";

    [Fact]
    public async Task The_password_field_starts_read_only_and_without_a_stored_hint()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        CredentialSettingsViewModel credentials = context.Settings.Email.Credentials;

        Assert.False(credentials.HasStoredPassword);
        Assert.Equal(CredentialSettingsViewModel.EmptyHint, credentials.Hint);
        Assert.Equal(string.Empty, credentials.Password.Value);
        Assert.False(credentials.Password.IsEditing);
        Assert.True(credentials.Password.IsReadOnly);
    }

    [Fact]
    public async Task The_password_is_never_preloaded_and_the_field_says_there_is_one_stored()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        Assert.True(await context.Settings.SaveAsync());

        await context.Settings.LoadAsync();

        CredentialSettingsViewModel credentials = context.Settings.Email.Credentials;

        Assert.True(credentials.HasStoredPassword);
        Assert.Equal(CredentialSettingsViewModel.StoredHint, credentials.Hint);
        Assert.Equal(string.Empty, credentials.Password.Value);
        Assert.DoesNotContain(Secret, credentials.Password.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_pencil_enables_only_the_password_field_and_cancelling_restores_the_empty_value()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        Assert.True(await context.Settings.SaveAsync());
        await context.Settings.LoadAsync();

        ValidatedFieldViewModel password = context.Settings.Email.Password;

        password.BeginEditCommand.Execute(null);

        Assert.True(password.IsEditing);
        Assert.False(password.IsReadOnly);
        Assert.True(context.Settings.Email.Account.IsReadOnly, "el lápiz habilita ese campo y sólo ese.");

        password.Value = Secret;
        await password.PendingValidation;
        Assert.True(context.Settings.CanSave);

        password.CancelEditCommand.Execute(null);
        await password.PendingValidation;

        Assert.Equal(string.Empty, password.Value);
        Assert.True(password.IsReadOnly);
        Assert.False(context.Settings.CanSave);
    }

    [Fact]
    public async Task Clearing_the_credentials_empties_the_password_and_forgets_the_stored_hint()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        Assert.True(await context.Settings.SaveAsync());
        await context.Settings.LoadAsync();

        CredentialSettingsViewModel credentials = context.Settings.Email.Credentials;

        credentials.Password.Value = Secret;
        credentials.Clear();

        Assert.Equal(string.Empty, credentials.Password.Value);
        Assert.False(credentials.HasStoredPassword);
        Assert.Equal(CredentialSettingsViewModel.EmptyHint, credentials.Hint);
    }

    [Fact]
    public async Task The_card_hint_never_contains_the_stored_secret()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        Assert.True(await context.Settings.SaveAsync());
        await context.Settings.LoadAsync();

        CredentialSettingsViewModel credentials = context.Settings.Email.Credentials;

        Assert.DoesNotContain(Secret, credentials.Hint, StringComparison.Ordinal);
        Assert.Equal(Account, context.Settings.Email.Account.Value);
    }
}
