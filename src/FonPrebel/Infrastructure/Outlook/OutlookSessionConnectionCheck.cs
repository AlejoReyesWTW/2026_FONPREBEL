using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// §2.14, §2.9.3 y §2.30 r5 (spec 0.31, S67): comprobación del correo. S174 (T121, spec 0.67): la
/// comprobación —la automática de cada intervalo y la manual del botón «Comprobar conexión»— <b>nunca</b>
/// inicia sesión ni abre el navegador: sólo consulta el estado de la sesión que la base local ya guarda
/// (el camino de estado guardado que existía como respaldo) y lo informa, sin tomar el perfil de Edge de
/// la aplicación. El <b>envío</b> y el <b>reingreso explícito</b> (el botón «Iniciar sesión de nuevo con
/// la cuenta configurada») sí inician sesión por Edge, igual que siempre.
/// </summary>
/// <remarks>
/// <para>
/// Antes (S69 y S172, spec 0.32-0.66) la comprobación validaba la sesión de verdad a través del motor, y
/// con la cuenta sin registrar el motor descartaba la sesión y volvía a entrar: la verificación tomaba el
/// perfil de Edge y dejaba el reingreso del analista esperando sin poder empezar. La regla nueva la fija
/// el analista: la verificación no abre el navegador ni inicia sesión; el estado guardado lo escribe el
/// motor al enviar o al reingresar (§2.30 r5).
/// </para>
/// <para>
/// La regla de honestidad sigue igual: nunca verde sin una comprobación real. El verde de acá es el del
/// estado guardado «Activa» que dejó una comprobación real del motor (con su hora); caducada o desconocida
/// informa que hay que ingresar de nuevo al enviar correos. La cuenta registrada de la sesión (S166) se
/// sigue leyendo para el aviso de desajuste del aviso ámbar de Conexiones.
/// </para>
/// </remarks>
public sealed class OutlookSessionConnectionCheck : IEmailConnectionCheck
{
    /// <summary>Motivo cuando no hay un correo activo configurado.</summary>
    public const string NotConfiguredReason = "sin configurar";

    /// <summary>Motivo cuando el estado guardado dejó la sesión de Outlook caducada.</summary>
    public const string SessionExpiredReason = "sesión de Outlook caducada";

    /// <summary>Motivo cuando la sesión de Outlook todavía no se ha comprobado.</summary>
    public const string UncheckedReason = "sesión sin comprobar";

    private const string TargetKey = "email";

    private const string TargetName = "Correo";

    private readonly IAppConfigurationStore _configurationStore;

    /// <param name="configurationStore">Configuración local: acá vive la cuenta registrada de la sesión (S166).</param>
    public OutlookSessionConnectionCheck(IAppConfigurationStore configurationStore)
    {
        ArgumentNullException.ThrowIfNull(configurationStore);

        _configurationStore = configurationStore;
    }

    /// <inheritdoc />
    public async Task<ConnectionProbeResult> CheckAsync(
        EmailSettings settings,
        CancellationToken cancellationToken = default,
        bool automaticCheck = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        cancellationToken.ThrowIfCancellationRequested();

        DateTimeOffset attemptedAt = DateTimeOffset.UtcNow;

        if (string.IsNullOrWhiteSpace(settings.Account))
        {
            return NotConfigured(attemptedAt);
        }

        // S174: la comprobación —automática o manual, con el perfil libre u ocupado— siempre lee el estado
        // guardado y jamás pide la sesión al motor: no abre Edge, no inicia sesión y no toma el perfil.
        // El parámetro automaticCheck conserva el contrato del monitor (S172); ya no cambia nada acá.
        return await StoredState(settings, attemptedAt).ConfigureAwait(false);
    }

    /// <summary>Sin correo activo no hay sesión que informar: no se abre el navegador.</summary>
    private static ConnectionProbeResult NotConfigured(DateTimeOffset attemptedAt) =>
        ConnectionProbeResult.Unchecked(
            TargetKey,
            TargetName,
            attemptedAt,
            NotConfiguredReason,
            "Sin comprobar: sin configurar. Falta el correo activo en Configuración.");

    /// <summary>
    /// S174: lectura del estado guardado. Activa ⇒ «la sesión de Outlook está activa para la cuenta …
    /// (comprobada …)»; caducada o desconocida ⇒ «hay que ingresar de nuevo al enviar correos». Nunca abre
    /// Edge, no espera 2FA y no toma el perfil de la aplicación.
    /// </summary>
    private async Task<ConnectionProbeResult> StoredState(EmailSettings settings, DateTimeOffset attemptedAt)
    {
        const long durationMilliseconds = 0;

        string account = AccountOf(settings);
        string? registered = await ReadRegisteredSessionAccountAsync(attemptedAt).ConfigureAwait(false);

        if (settings.SessionState is not { } state)
        {
            return WithSessionAccount(
                ConnectionProbeResult.Unchecked(
                    TargetKey,
                    TargetName,
                    attemptedAt,
                    UncheckedReason,
                    $"Sin comprobar: la sesión de Outlook de la cuenta {account} todavía no se ha comprobado. " +
                    "Hay que ingresar de nuevo al enviar correos."),
                registered,
                account);
        }

        if (state == EmailSessionState.ACTIVA)
        {
            return WithSessionAccount(
                ConnectionProbeResult.Online(
                    TargetKey,
                    TargetName,
                    attemptedAt,
                    durationMilliseconds,
                    $"Responde: la sesión de Outlook está activa para la cuenta {account} " +
                    $"(comprobada {When(settings)}; {SessionAccountNote(registered, account)})."),
                registered,
                account);
        }

        return WithSessionAccount(
            ConnectionProbeResult.Offline(
                TargetKey,
                TargetName,
                attemptedAt,
                durationMilliseconds,
                SessionExpiredReason,
                $"No responde: sesión de Outlook caducada para la cuenta {account} (comprobada {When(settings)}). " +
                "Hay que ingresar de nuevo al enviar correos."),
            registered,
            account);
    }

    /// <summary>La cuenta que se está informando, tal como la guarda Configuración (S71); nunca la contraseña.</summary>
    private static string AccountOf(EmailSettings settings) => settings.Account?.Trim() ?? string.Empty;

    /// <summary>
    /// §2.30 r29 (spec 0.61, S166): la cuenta de la sesión es la registrada al iniciar sesión en el perfil
    /// propio. Si coincide con la configurada, la línea la nombra; si no, lo dice con honestidad y nombra la
    /// configurada sólo como configurada (nunca la cuenta ajena).
    /// </summary>
    internal static string SessionAccountNote(string? registered, string configured)
    {
        if (OutlookSessionAccountRules.Matches(registered, configured))
        {
            return "cuenta de la sesión: " + configured;
        }

        return string.IsNullOrWhiteSpace(registered)
            ? "sin cuenta de sesión registrada; la configurada es " + configured
            : "la cuenta registrada de la sesión no es la configurada; la configurada es " + configured;
    }

    /// <summary>S166: verdadero sólo con una cuenta registrada distinta de la configurada; sin registro no hay desajuste.</summary>
    internal static bool IsSessionMismatch(string? registered, string configured) =>
        !string.IsNullOrWhiteSpace(registered)
        && !string.IsNullOrWhiteSpace(configured)
        && !OutlookSessionAccountRules.Matches(registered, configured);

    private ConnectionProbeResult WithSessionAccount(
        ConnectionProbeResult result,
        string? registered,
        string account) =>
        result with { SessionAccountMismatch = IsSessionMismatch(registered, account) };

    private async Task<string?> ReadRegisteredSessionAccountAsync(DateTimeOffset attemptedAt)
    {
        try
        {
            ConfigurationReadResult<string> read = await _configurationStore
                .ReadTextAsync(AppConfigurationKeys.SessionAccount)
                .ConfigureAwait(false);

            return read.Succeeded ? read.Value : null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Serilog.ILogger logger = Serilog.Log.Logger;
            logger.Warning(
                "No se pudo leer la cuenta registrada de la sesión de Outlook en la comprobación de {Momento:l} ({Tipo:l}).",
                attemptedAt,
                exception.GetType().Name);

            return null;
        }
    }

    /// <summary>Hora legible de la comprobación guardada, en la hora local del equipo.</summary>
    private static string When(EmailSettings settings)
    {
        if (settings.SessionCheckedAtUtc is not DateTime checkedAtUtc)
        {
            return "sin hora";
        }

        return checkedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }
}
