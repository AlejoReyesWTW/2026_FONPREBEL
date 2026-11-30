using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Sección Correo (V4 y §1.1 del diseño de configuración). Todos los valores están pendientes de
/// confirmar con TI, así que la sección se muestra vacía salvo lo que ya esté guardado.
/// </summary>
/// <remarks>
/// S34 (A41): los campos del correo son opcionales —se marcan en amarillo— porque el primer proceso corre
/// sin correo: sólo se generan y envían cuando están configurados.
/// S37 (A45): la tarjeta «Proxy» desapareció y el proxy vive al final de esta tarjeta, también opcional.
/// </remarks>
public sealed class EmailSettingsViewModel : SettingsSectionViewModel
{
    private readonly IAppConfigurationStore _configurationStore;
    private readonly IEmailSettingsStore _emailStore;

    public EmailSettingsViewModel(
        IAppConfigurationStore configurationStore,
        IEmailSettingsStore emailStore,
        TimeSpan? minimumIndicatorDuration = null)
        : base("Correo", minimumIndicatorDuration)
    {
        ArgumentNullException.ThrowIfNull(configurationStore);
        ArgumentNullException.ThrowIfNull(emailStore);

        _configurationStore = configurationStore;
        _emailStore = emailStore;

        Host = AddField(
            EmailSettingsValidation.HostParameter,
            EmailSettingsValidation.ValidateHost,
            hint: "Por ejemplo: smtp.prebel.com.co",
            isRequired: false);

        Port = AddField(
            EmailSettingsValidation.PortParameter,
            EmailSettingsValidation.ValidatePort,
            hint: "Por ejemplo: 587",
            isRequired: false);

        Security = AddField(
            EmailSettingsValidation.SecurityParameter,
            EmailSettingsValidation.ValidateSecurity,
            hint: "Por ejemplo: StartTls",
            isRequired: false);

        Sender = AddField(
            EmailSettingsValidation.SenderParameter,
            EmailSettingsValidation.ValidateSender,
            hint: "Por ejemplo: nombre@prebel.com.co",
            isRequired: false);

        Account = AddField(
            EmailSettingsValidation.AccountParameter,
            value => EmailSettingsValidation.ValidateAccount(value, requiredByProtocol: false),
            hint: "Sólo si el servidor pide usuario.",
            isRequired: false);

        SendTimeout = AddField(
            EmailSettingsValidation.SendTimeoutParameter,
            EmailSettingsValidation.ValidateSendTimeout,
            hint: "En segundos. Por ejemplo: 30",
            isRequired: false);
    }

    /// <summary>Servidor de correo.</summary>
    public ValidatedFieldViewModel Host { get; }

    /// <summary>Puerto del servidor de correo.</summary>
    public ValidatedFieldViewModel Port { get; }

    /// <summary>Seguridad de la conexión.</summary>
    public ValidatedFieldViewModel Security { get; }

    /// <summary>Remitente visible.</summary>
    public ValidatedFieldViewModel Sender { get; }

    /// <summary>Cuenta de correo; condicional según el protocolo.</summary>
    public ValidatedFieldViewModel Account { get; }

    /// <summary>Tiempo máximo de espera por envío, en segundos.</summary>
    public ValidatedFieldViewModel SendTimeout { get; }

    public override async Task<ConfigurationStoreOutcome> LoadAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationReadResult<EmailSettings> settings = await _emailStore
            .ReadAsync(cancellationToken)
            .ConfigureAwait(true);

        if (!settings.Succeeded)
        {
            return settings.Outcome;
        }

        EmailSettings values = settings.Value ?? EmailSettings.Empty;

        Host.Value = values.Host ?? string.Empty;
        Port.Value = values.Port?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        Security.Value = values.Security ?? string.Empty;
        Sender.Value = values.SenderAddress ?? string.Empty;
        Account.Value = values.Account ?? string.Empty;

        ConfigurationIntResult timeout = await _configurationStore
            .ReadIntAsync(AppConfigurationKeys.SendTimeoutSeconds, cancellationToken)
            .ConfigureAwait(true);

        if (!timeout.Succeeded)
        {
            return timeout.Outcome;
        }

        SendTimeout.Value = ToText(timeout);

        return ConfigurationStoreOutcome.Succeeded;
    }

    public override async Task<ConfigurationWriteResult> SaveAsync(CancellationToken cancellationToken = default)
    {
        // §2.9.2 r16: un número vacío es un parámetro pendiente y se guarda nulo; un valor escrito que no
        // es un entero ya quedó bloqueado por la validación del campo y nunca llega hasta acá.
        if (!TryReadPendingNumber(Port, out int? port) || !TryReadPendingNumber(SendTimeout, out int? timeoutSeconds))
        {
            return ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.InvalidValue);
        }

        EmailSettings settings = new(
            Host.Value,
            port,
            Security.Value,
            Account.Value,
            Sender.Value);

        ConfigurationWriteResult email = await _emailStore.WriteAsync(settings, cancellationToken).ConfigureAwait(true);
        if (!email.Succeeded)
        {
            return email;
        }

        return await _configurationStore
            .WriteIntAsync(AppConfigurationKeys.SendTimeoutSeconds, timeoutSeconds, cancellationToken)
            .ConfigureAwait(true);
    }
}
