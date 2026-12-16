using FonPrebel.Presentation.ViewModels.Config;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// §2.9.3 r1 y r6 (spec 0.33, S72): la mitad de credenciales de la tarjeta «Correo y credenciales» precarga la
/// contraseña guardada para mostrarla enmascarada en su campo; se edita con el lápiz como los demás, avisa
/// cuando hay una contraseña guardada y se vacía al eliminar el correo. La interfaz anterior —contraseña
/// anterior, nueva y confirmación— se retiró en la versión 0.31 (S67).
/// </summary>
public sealed class CredentialSettingsViewModelTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "contrasena-de-prueba";
    private const string NewSecret = "contrasena-nueva-de-prueba";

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
    public async Task The_stored_password_is_loaded_masked_and_the_field_says_there_is_one_stored()
    {
        using ConfigurationTestContext context = new();
        await context.SeedActiveEmailAsync(Account, Secret);

        await context.LoadAsync();

        CredentialSettingsViewModel credentials = context.Settings.Email.Credentials;

        Assert.True(credentials.HasStoredPassword);
        Assert.Equal(CredentialSettingsViewModel.StoredHint, credentials.Hint);
        Assert.Equal(Secret, credentials.Password.Value);
        Assert.True(credentials.Password.IsReadOnly, "sin el lápiz el campo no acepta escritura.");
    }

    [Fact]
    public async Task The_pencil_enables_only_the_password_field_and_cancelling_restores_the_stored_password()
    {
        using ConfigurationTestContext context = new();
        await context.SeedActiveEmailAsync(Account, Secret);
        await context.LoadAsync();

        ValidatedFieldViewModel password = context.Settings.Email.Password;

        password.BeginEditCommand.Execute(null);

        Assert.True(password.IsEditing);
        Assert.False(password.IsReadOnly);
        Assert.True(context.Settings.Email.Account.IsReadOnly, "el lápiz habilita ese campo y sólo ese.");

        password.Value = NewSecret;
        await password.PendingValidation;
        Assert.True(context.Settings.CanSave);

        password.CancelEditCommand.Execute(null);
        await password.PendingValidation;

        Assert.Equal(Secret, password.Value);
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
