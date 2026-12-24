using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Outlook;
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
    /// Descarta la sesión guardada del perfil propio (cookies y almacenamiento del sitio) y vuelve a abrir Edge,
    /// avisando en la bitácora con el motivo exacto. Nunca nombra la cuenta ajena.
    /// </summary>
    /// <remarks>
    /// S176 (spec 0.69): desde esta versión el descarte es el <b>borrado del perfil propio de la aplicación</b>
    /// —la carpeta exacta que la app usa, borrada completa y recreada con la pre-semilla de S169— porque el
    /// perfil de Edge está firmado con una cuenta Microsoft y esa sesión del navegador vuelve a autenticar
    /// Outlook por SSO después de limpiar sólo cookies; las cookies y el almacenamiento del sitio quedan como
    /// acompañe, y el borrado fallido detiene el flujo con su motivo real (nunca se sigue como si la sesión
    /// hubiera quedado descartada). El Edge personal del analista y toda carpeta parecida jamás se tocan.
    /// S179 (spec 0.72): la reapertura respeta el modo — el reingreso (<c>Renew</c>) vuelve a abrir con
    /// ventana visible, para que el analista vea el proceso; el envío y la validación, en segundo plano.
    /// </remarks>
    private async Task<OutlookBrowserGate> DiscardAndReopenAsync(
        IOutlookBrowser browser,
        string notice,
        OutlookSessionMode mode,
        CancellationToken cancellationToken)
    {
        _logger.LogWarning("{Aviso:l}", notice);
        Publish(OutlookSessionPhase.Checking, notice);
        await browser.DiscardSessionAsync(cancellationToken).ConfigureAwait(false);
        SignedInAccount = null;
        await browser.OpenAsync(cancellationToken, headless: mode != OutlookSessionMode.Renew).ConfigureAwait(false);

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

    /// <summary>S169 (spec 0.63): verdadero sólo cuando la operación recuperó el primer arranque de
    /// Edge con la ventana visible; su aviso acompaña al resultado que ve el analista.</summary>
    private bool _recoveredFromFirstRun;

    /// <summary>S169 (spec 0.63): verdadero cuando el perfil propio ya quedó inicializado en un
    /// arranque anterior. Sin marca (o sin base) se asume que no: es el primer arranque.</summary>
    private async Task<bool> IsProfileInitializedAsync(CancellationToken cancellationToken)
    {
        ConfigurationReadResult<string> read = await _configurationStore
            .ReadTextAsync(AppConfigurationKeys.ProfileInitialized, cancellationToken)
            .ConfigureAwait(false);

        return read.Succeeded
            && string.Equals(read.Value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// S169 (spec 0.63): deja la marca de perfil inicializado cuando una comprobación de sesión
    /// terminó bien —el primer arranque quedó en pie—. Si la base no la guardó, la bitácora lo dice y
    /// el perfil se comporta como sin inicializar (un reintento visible único más, si hace falta).
    /// </summary>
    private async Task MarkProfileInitializedAsync(CancellationToken cancellationToken)
    {
        ConfigurationWriteResult write = await _configurationStore
            .WriteTextAsync(AppConfigurationKeys.ProfileInitialized, "true", cancellationToken)
            .ConfigureAwait(false);

        if (write.Succeeded)
        {
            _logger.LogInformation(
                "Sesión de Outlook: el perfil propio de Edge quedó inicializado; los arranques siguen en segundo plano.");
        }
        else
        {
            _logger.LogWarning(
                "Sesión de Outlook: no se pudo registrar la inicialización del perfil de Edge ({Resultado}).",
                write.Outcome);
        }
    }

    /// <summary>
    /// S169 (spec 0.63) y S170 (spec 0.64): el camino del primer arranque de un perfil que nunca se
    /// inicializó. La apertura headless muere al instante (la importación de bienvenida de Edge,
    /// exitCode 21); la aplicación avisa sin pedirle nada al analista, reintenta una sola vez con
    /// ventana visible —la apertura cierra él mismo la pantalla de bienvenida si aparece— y continúa
    /// con el flujo de siempre. Un segundo fallo sale con el motivo del arranque, sin bucle.
    /// S170: el navegador lo usa y lo destruye <b>quien lo recibe</b> —<c>RunAsync</c> lo declara con su
    /// propio <c>await using</c> al recibirlo—, así que este método <b>no</b> lo declara con
    /// <c>await using</c>: el <c>await using</c> de aquí destruía Edge al salir del método y quien lo
    /// recibía llegaba un navegador ya cerrado («El navegador de Outlook no está abierto.»; defecto
    /// visto en producción el 23/12/2026: la comprobación fallaba sin que Edge se abriera a la vista,
    /// porque en realidad se abría headless y se cerraba al instante). S171: la destrucción queda
    /// garantizada en <b>toda</b> salida en la que el navegador todavía no tiene dueño —el aviso de la
    /// fase «Comprobando» se publica dentro del <c>try</c> cuyo <c>catch</c> destruye, así que también
    /// si un suscriptor de fase lanza antes del primer intento— y cuando la apertura falla el
    /// <b>motivo real del arranque siempre gana</b>: un fallo al destruir el navegador no reemplaza la
    /// excepción original, y una fábrica que no entrega navegador no rompe la salida.
    /// </summary>
    private async Task<IOutlookBrowser> OpenWithFirstRunRecoveryAsync(
        OutlookSessionMode mode,
        CancellationToken cancellationToken)
    {
        IOutlookBrowser browser = _browserFactory.Create();

        try
        {
            // S171: el aviso vive dentro del try cuyo catch destruye el navegador: si un suscriptor de
            // fase lanza antes del primer intento de apertura, no queda una ventana de Edge huérfana.
            Publish(OutlookSessionPhase.Checking, "Comprobando la sesión de Outlook en Edge.");

            try
            {
                // S179 (spec 0.72): el reingreso (Renew) abre visible desde la primera apertura, para que el
                // analista vea el proceso y complete el doble factor en la misma ventana; el envío y la
                // validación siguen abriendo en segundo plano (S102).
                await browser.OpenAsync(cancellationToken, headless: mode != OutlookSessionMode.Renew)
                    .ConfigureAwait(false);

                return browser;
            }
            catch (Exception exception) when (OutlookLaunchDiedAtStartup(exception))
            {
                if (await IsProfileInitializedAsync(cancellationToken).ConfigureAwait(false))
                {
                    // S169: el perfil ya funciona; un fallo de arranque ya no es primer arranque y no se
                    // reabre visible: el motivo del lanzamiento sigue su camino de siempre.
                    throw;
                }

                _logger.LogWarning(
                    "Sesión de Outlook: el primer arranque de Edge murió al instante ({Tipo:l}); se reintenta una " +
                    "vez con ventana visible para que la aplicación cierre su pantalla de bienvenida.",
                    exception.GetType().Name);
                _recoveredFromFirstRun = true;
                Publish(OutlookSessionPhase.Checking, WelcomeWindowNotice);

                try
                {
                    await browser.OpenAsync(cancellationToken, headless: false).ConfigureAwait(false);

                    return browser;
                }
                catch (Exception retryFailure)
                {
                    // Máximo un reintento: el segundo fallo sale con el motivo del arranque, sin bucle,
                    // y nunca se confunde con el fallo del descarte de la sesión.
                    throw new OutlookLaunchDiedException(
                        OutlookSessionFailureReason.ProfileUnopenable,
                        retryFailure);
                }
            }
        }
        catch (Exception)
        {
            // S170: el navegador nunca llegó a su dueño (RunAsync), así que si la apertura falla se
            // destruye antes de propagar el fallo, para no dejar una ventana de Edge huérfana.
            // S171: la destrucción no puede pisar el motivo real del fallo —su excepción nunca
            // reemplaza a la original— y un producto nulo de la fábrica no rompe la salida.
            try
            {
                if (browser is not null)
                {
                    await browser.DisposeAsync().ConfigureAwait(false);
                }
            }
            catch (Exception disposalFailure)
            {
                _logger.LogWarning(
                    "Sesión de Outlook: no se pudo destruir el navegador tras el fallo del arranque ({Tipo:l}); el motivo del fallo de la apertura sigue su camino.",
                    disposalFailure.GetType().Name);
            }

            throw;
        }
    }

    /// <summary>
    /// S169: verdadero sólo para el perfil del defecto del analista: Edge arrancó y el proceso murió
    /// al instante —el «Target page, context or browser has been closed» del lanzamiento, el
    /// exitCode 21 de la importación de bienvenida—. El perfil ocupado y las demás causas de S168 no
    /// son primer arranque y no tienen reintento visible.
    /// </summary>
    private static bool OutlookLaunchDiedAtStartup(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            string message = current.Message ?? string.Empty;

            if (message.Contains("Target page, context or browser has been closed", StringComparison.Ordinal)
                || message.Contains("process did exit", StringComparison.Ordinal)
                || message.Contains("TargetClosedException", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class OutlookLaunchDiedException : Exception
    {
        public OutlookLaunchDiedException(string reason, Exception innerException)
            : base(reason, innerException)
        {
        }
    }
}
