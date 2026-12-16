using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Tarjeta «Correo y credenciales» (§2.9.3, spec 0.34): tres campos editables, <b>Correo</b>,
/// <b>Contraseña</b> y <b>Copia (CC)</b>, con el vacío permitido. El servidor, el puerto, la seguridad, el
/// remitente y el tiempo de espera por envío se retiraron en la versión 0.31; el proxy sigue al final de la
/// tarjeta (S37).
/// </summary>
/// <remarks>
/// Un solo correo activo: al guardar un correo nuevo, el anterior queda inactivo en la base (§2.9.3 r4). Sin
/// correo activo la fase de envío queda inactiva con la leyenda <see cref="MissingEmailLegend"/> (§2.9.3 r2).
/// La contraseña guardada se carga enmascarada en el campo Contraseña y su ojo la revela mientras se mantiene
/// pulsado; guardar sin tocarla conserva el mismo secreto guardado (§2.9.3 r6, spec 0.33, S72).
/// </remarks>
public sealed partial class EmailSettingsViewModel : SettingsSectionViewModel
{
    /// <summary>Título de la tarjeta (§2.9.3).</summary>
    public const string CardTitle = "Correo y credenciales";

    /// <summary>Leyenda de la fase de envío cuando no hay correo activo (§2.9.3 r2, §2.30 r13).</summary>
    public const string MissingEmailLegend = "Para enviar correos, debe configurar un correo";

    private readonly IEmailSettingsStore _emailStore;

    /// <summary>Contraseña guardada que se precargó en el campo; nula si no hay secreto utilizable.</summary>
    private string? _prefilledPassword;

    /// <summary>Verdadero si hay un correo activo guardado; la pantalla lo usa para la leyenda (§2.9.3 r2).</summary>
    [ObservableProperty]
    private bool _hasActiveEmail;

    public EmailSettingsViewModel(
        IEmailSettingsStore emailStore,
        TimeSpan? minimumIndicatorDuration = null)
        : base(CardTitle, minimumIndicatorDuration)
    {
        ArgumentNullException.ThrowIfNull(emailStore);

        _emailStore = emailStore;

        Account = AddField(
            EmailSettingsValidation.AccountParameter,
            EmailSettingsValidation.ValidateAccount,
            hint: "Por ejemplo: seguros.fonprebel@prebel.com.co",
            isRequired: false);

        Password = AddField(
            EmailSettingsValidation.PasswordParameter,
            EmailSettingsValidation.ValidatePassword,
            hint: CredentialSettingsViewModel.EmptyHint,
            isRequired: false);

        Cc = AddField(
            EmailSettingsValidation.CcParameter,
            EmailSettingsValidation.ValidateCc,
            hint: "Opcional. Una o varias direcciones separadas por ; o ,",
            isRequired: false);

        Credentials = new CredentialSettingsViewModel(Password);
    }

    /// <summary>Correo: vacío permitido; si está escrito, formato de dirección (§2.9.3 r1).</summary>
    public ValidatedFieldViewModel Account { get; }

    /// <summary>
    /// Contraseña: vacía permitida, enmascarada; muestra la contraseña guardada al cargar (§2.9.3 r1 y r6).
    /// </summary>
    public ValidatedFieldViewModel Password { get; }

    /// <summary>Copia (CC): opcional, una o varias direcciones separadas por ; o , (§2.9.3 r7).</summary>
    public ValidatedFieldViewModel Cc { get; }

    /// <summary>Mitad de credenciales de la tarjeta: aviso de contraseña guardada y vaciado.</summary>
    public CredentialSettingsViewModel Credentials { get; }

    /// <summary>Texto de la leyenda de «sin correo», ligado a la vista (§2.9.3 r2).</summary>
    public string MissingEmailLegendText => MissingEmailLegend;

    /// <summary>Estado de la sesión de Outlook anotado en la base (§2.30 r5); lo usa T12.</summary>
    public EmailSessionState? SessionState { get; private set; }

    /// <summary>Momento en que se comprobó la sesión, en UTC (§2.30 r5).</summary>
    public DateTime? SessionCheckedAtUtc { get; private set; }

    public override async Task<ConfigurationStoreOutcome> LoadAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationReadResult<EmailSettings> read = await _emailStore
            .ReadAsync(cancellationToken)
            .ConfigureAwait(true);

        if (!read.Succeeded)
        {
            return read.Outcome;
        }

        Apply(read.Value ?? EmailSettings.Empty);

        return ConfigurationStoreOutcome.Succeeded;
    }

    public override async Task<ConfigurationWriteResult> SaveAsync(CancellationToken cancellationToken = default)
    {
        string account = Account.Value.Trim();
        if (!string.Equals(Account.Value, account, StringComparison.Ordinal))
        {
            Account.Value = account;
        }

        string cc = Cc.Value.Trim();
        if (!string.Equals(Cc.Value, cc, StringComparison.Ordinal))
        {
            Cc.Value = cc;
        }

        // S72: si el campo sigue con la contraseña guardada precargada, se guarda vacío para conservar el mismo
        // secreto cifrado sin volver a cifrarlo ni mover su fecha (§2.9.3 r6).
        string? passwordToWrite = string.Equals(Password.Value, _prefilledPassword, StringComparison.Ordinal)
            ? string.Empty
            : Password.Value;

        ConfigurationWriteResult write = await _emailStore
            .WriteAsync(account, passwordToWrite, cc, cancellationToken)
            .ConfigureAwait(true);

        if (!write.Succeeded)
        {
            return write;
        }

        // Se relee lo guardado para volver a dejar en el campo la contraseña vigente (una cuenta nueva con la
        // contraseña vacía deja la fila sin secreto, aunque la anterior lo tuviera).
        ConfigurationReadResult<EmailSettings> reloaded = await _emailStore
            .ReadAsync(cancellationToken)
            .ConfigureAwait(true);

        if (reloaded.Succeeded)
        {
            Apply(reloaded.Value ?? EmailSettings.Empty);
        }

        return ConfigurationWriteResult.Success;
    }

    /// <summary>
    /// §2.9.3 r3: elimina el correo activo sin borrar la fila, limpia el secreto cifrado y vacía los campos.
    /// Quien pregunta y confirma es la pantalla; este método ejecuta la eliminación ya confirmada.
    /// </summary>
    public async Task<ConfigurationWriteResult> DeleteAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationWriteResult result = await _emailStore
            .DeleteAsync(cancellationToken)
            .ConfigureAwait(true);

        if (!result.Succeeded)
        {
            return result;
        }

        Apply(EmailSettings.Empty);
        AcceptStoredValues();

        return ConfigurationWriteResult.Success;
    }

    private void Apply(EmailSettings values)
    {
        Account.Value = values.Account ?? string.Empty;
        Cc.Value = values.Cc ?? string.Empty;
        _prefilledPassword = values.HasPassword && !string.IsNullOrEmpty(values.StoredPassword)
            ? values.StoredPassword
            : null;
        Password.Value = _prefilledPassword ?? string.Empty;
        Credentials.HasStoredPassword = values.HasPassword;
        HasActiveEmail = !string.IsNullOrWhiteSpace(values.Account);
        SessionState = values.SessionState;
        SessionCheckedAtUtc = values.SessionCheckedAtUtc;
    }
}
