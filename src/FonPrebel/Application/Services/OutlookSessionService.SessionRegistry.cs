using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using Microsoft.Extensions.Logging;
using System.Globalization;

namespace FonPrebel.Application.Services;

/// <summary>
/// S166 (spec 0.61): el registro de la cuenta de la sesión y el descarte que lo acompaña. La cuenta con la que
/// la aplicación inició sesión la última vez vive en la clave <c>Outlook.SessionAccount</c> de la configuración
/// local; en blanco significa que todavía no se ingresó con ninguna cuenta. La lectura del DOM quedó como
/// diagnóstico de apoyo: no decide nada (la regla es la cuenta registrada), pero deja en la bitácora la forma
/// enmascarada de los candidatos para fijar los marcadores reales de la bandeja.
/// </summary>
public sealed partial class OutlookSessionService
{
    /// <summary>La cuenta registrada de la sesión, recortada; vacía cuando no hay ninguna.</summary>
    private async Task<string> ReadRegisteredSessionAccountAsync(CancellationToken cancellationToken)
    {
        ConfigurationReadResult<string> read = await _configurationStore
            .ReadTextAsync(AppConfigurationKeys.SessionAccount, cancellationToken)
            .ConfigureAwait(false);

        return read.Succeeded && read.Value is not null ? read.Value.Trim() : string.Empty;
    }

    /// <summary>
    /// Registra la cuenta con la que quedó iniciada la sesión —la configurada, porque el ingreso se hizo con
    /// sus credenciales— y la deja reportada para la pantalla. Si la base no la guardó, el ingreso sigue
    /// siendo válido pero la bitácora lo dice: la próxima comprobación repetirá el reingreso.
    /// </summary>
    private async Task RegisterSignedInAccountAsync(string account, CancellationToken cancellationToken)
    {
        ConfigurationWriteResult write = await _configurationStore
            .WriteTextAsync(AppConfigurationKeys.SessionAccount, account, cancellationToken)
            .ConfigureAwait(false);

        SignedInAccount = account;

        if (write.Succeeded)
        {
            _logger.LogInformation(
                "Sesión de Outlook: se registró la cuenta con la que se inició sesión en el perfil propio.");
        }
        else
        {
            _logger.LogWarning(
                "Sesión de Outlook: no se pudo registrar la cuenta de la sesión en la configuración local ({Resultado}).",
                write.Outcome);
        }
    }

    /// <summary>
    /// Descarta la sesión guardada del perfil propio (cookies y almacenamiento del sitio; nunca el perfil
    /// completo ni el Edge personal del usuario) y vuelve a abrir Edge en segundo plano, avisando en la
    /// bitácora con el motivo exacto. Nunca nombra la cuenta ajena.
    /// </summary>
    private async Task<OutlookBrowserGate> DiscardAndReopenAsync(
        IOutlookBrowser browser,
        string notice,
        CancellationToken cancellationToken)
    {
        _logger.LogWarning("{Aviso:l}", notice);
        Publish(OutlookSessionPhase.Checking, notice);
        await browser.DiscardSessionAsync(cancellationToken).ConfigureAwait(false);
        SignedInAccount = null;
        await browser.OpenAsync(cancellationToken, headless: true).ConfigureAwait(false);

        return await browser.InspectAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Diagnóstico de apoyo (S166): con la sesión aceptada por su cuenta registrada, la lectura del DOM sólo
    /// avisa si muestra otra cuenta; no descarta ni bloquea nada. La cuenta ajena nunca se nombra.
    /// </summary>
    private async Task WarnIfDomAccountDiffersAsync(
        IOutlookBrowser browser,
        string account,
        CancellationToken cancellationToken)
    {
        string? domAccount = await browser.GetSignedInAccountAsync(cancellationToken).ConfigureAwait(false);

        if (OutlookSessionAccountRules.IsForeign(domAccount, account))
        {
            _logger.LogWarning(
                "Sesión de Outlook: el DOM muestra una cuenta distinta de la registrada; la sesión sigue la cuenta registrada (la cuenta ajena no se nombra).");
        }
    }

    private OutlookSessionResult WithoutCredentials(EmailLoginResult login)
    {
        if (string.IsNullOrWhiteSpace(login.Account))
        {
            _logger.LogWarning("Ingreso a Outlook: no hay correo activo configurado; no se abre el navegador.");
            Publish(OutlookSessionPhase.Unavailable, NotConfiguredMessage);
            return new OutlookSessionResult(OutlookSessionOutcome.NotConfigured, 0, NotConfiguredMessage);
        }
        _logger.LogWarning("Ingreso a Outlook: el correo activo no tiene una contraseña utilizable; no se abre el navegador.");
        Publish(OutlookSessionPhase.Unavailable, CredentialsUnavailableMessage);
        return new OutlookSessionResult(OutlookSessionOutcome.CredentialsUnavailable, 0, CredentialsUnavailableMessage);
    }

    /// <summary>
    /// §2.30 r5: anota el estado de la sesión (Activa o Caducada) con su hora en la base local y lo publica
    /// para la pantalla; si la base no lo guardó, la bitácora lo dice. La cuenta con la que corresponde la
    /// sesión la fija el registro de <see cref="RegisterSignedInAccountAsync"/>, no este marcado.
    /// </summary>
    private async Task MarkSessionAsync(EmailSessionState state, CancellationToken cancellationToken)
    {
        DateTime checkedAtUtc = DateTime.UtcNow;
        string label = state == EmailSessionState.ACTIVA ? "Activa" : "Caducada";
        string time = checkedAtUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        ConfigurationWriteResult write = await _credentials
            .UpdateSessionStateAsync(state, checkedAtUtc, cancellationToken)
            .ConfigureAwait(false);
        if (write.Succeeded)
        {
            _logger.LogInformation("Sesión de Outlook: {Estado:l}, comprobada a las {Hora:l}.", label, time);
        }
        else
        {
            _logger.LogWarning(
                "Sesión de Outlook: {Estado:l}, comprobada a las {Hora:l}, pero no se pudo anotar en la base local ({Resultado}).",
                label,
                time,
                write.Outcome);
        }
        Publish(
            state == EmailSessionState.ACTIVA ? OutlookSessionPhase.Active : OutlookSessionPhase.Expired,
            state == EmailSessionState.ACTIVA
                ? $"Sesión de Outlook: Activa, comprobada a las {time}."
                : $"Sesión de Outlook: Caducada, comprobada a las {time}.");
    }

    /// <summary>Publica el estado del motor para la pantalla y los suscriptores del cambio.</summary>
    private void Publish(OutlookSessionPhase phase, string message)
    {
        OutlookSessionStatus status = new(phase, message, DateTime.UtcNow);
        Volatile.Write(ref _status, status);
        StatusChanged?.Invoke(this, status);
    }

    /// <summary>
    /// S168: el resultado del fallo del navegador. El motivo corto y accionable llega a la tarjeta sólo
    /// cuando el mensaje de la excepción es seguro —sin rutas del usuario, sin correos y sin arrastrar la
    /// contraseña—; si no, queda el motivo de siempre como respaldo. El detalle técnico completo (con la
    /// excepción original si la apertura la envolvió) queda en la bitácora de errores, sin secretos (§2.29 r3).
    /// </summary>
    private OutlookSessionResult UnavailableOutcome(Exception exception, string password)
    {
        string detail = Sanitize(exception, password);
        string? reason = ShortFailureMessage(exception, password);

        if (exception.InnerException is { } inner)
        {
            detail = $"{detail} — {inner.GetType().Name}: {Sanitize(inner, password)}";
        }

        if (reason is null)
        {
            _logger.LogError(
                "No se pudo comprobar la sesión de Outlook en Edge ({Tipo:l}): {Motivo:l}",
                exception.GetType().Name,
                detail);
        }
        else
        {
            _logger.LogError(
                "No se pudo comprobar la sesión de Outlook en Edge ({Tipo:l}): {Motivo:l} — detalle técnico: {Detalle:l}",
                exception.GetType().Name,
                reason,
                detail);
        }

        Publish(OutlookSessionPhase.Unavailable, reason ?? UnavailableMessage);

        return new OutlookSessionResult(OutlookSessionOutcome.Failed, 0, reason ?? UnavailableMessage);
    }

    /// <summary>Quita la contraseña del mensaje de una excepción antes de que llegue a la bitácora (§2.29 r3).</summary>
    private static string Sanitize(Exception exception, string password)
    {
        string message = exception.Message;
        return string.IsNullOrEmpty(password)
            ? message
            : message.Replace(password, "***", StringComparison.Ordinal);
    }


    /// <summary>
    /// S168: el mensaje de una excepción puede llegar a la tarjeta (mini-log de Conexiones y pantalla del
    /// envío) sólo cuando es corto y no puede arrastrar nada sensible: sin rutas del usuario (barra
    /// invertida o barra), sin direcciones de correo y sin la contraseña (§2.29 r3). Si no pasa la guardia,
    /// nulo: la tarjeta muestra el motivo de siempre («No se pudo comprobar la sesión de Outlook en Edge.»).
    /// </summary>
    private static string? ShortFailureMessage(Exception exception, string password)
    {
        string message = exception.Message?.Trim() ?? string.Empty;

        if (message.Length == 0 || message.Length > 200)
        {
            return null;
        }

        if (message.Contains('\\') || message.Contains('/') || message.Contains('@'))
        {
            return null;
        }

        if (!string.IsNullOrEmpty(password)
            && message.Contains(password, StringComparison.Ordinal))
        {
            return null;
        }

        return message;
    }
}
