using System.Diagnostics;
using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// §2.14, §2.9.3 y §2.30 r5 (spec 0.31, S67): comprobación del correo. Por omisión valida la sesión de Outlook
/// de verdad a través del motor de la trampilla (<see cref="OutlookSessionService"/>), que abre Edge con el
/// perfil propio, igual que el destino de archivos valida su carpeta. Mientras una tanda de envío tiene tomado
/// el perfil de Edge de Outlook, la comprobación lee el estado de la sesión que la base local ya guarda para no
/// abrir un segundo Edge sobre el mismo perfil.
/// </summary>
/// <remarks>
/// <para>
/// El estado de la sesión lo anota el motor cada vez que la comprueba (§2.30 r5). La comprobación tiene tope
/// de espera (R4-001, S69); el envío conserva su espera sin tope (§2.30 r4).
/// </para>
/// <para>
/// La regla es la misma de siempre: nunca verde sin comprobación real. Sin correo activo es «sin configurar»
/// y no se pide la sesión; si la sesión queda activa, el correo responde; si no queda activa tras los intentos
/// de ingreso o si Edge falla, falla con su motivo; sin contraseña utilizable sigue desconocido. S102: la
/// validación corre headless; si Outlook pide verificación en dos pasos informa gris de inmediato. Sólo el
/// camino de respaldo —con el perfil tomado por una tanda de envío— informa lo que la base ya tenía guardado,
/// y desde S172 (spec 0.66) también la verificación automática con la sesión confirmada y vigente.
/// </para>
/// </remarks>
public sealed class OutlookSessionConnectionCheck : IEmailConnectionCheck
{
    /// <summary>Motivo cuando no hay un correo activo configurado.</summary>
    public const string NotConfiguredReason = "sin configurar";

    /// <summary>Motivo cuando la última comprobación dejó la sesión de Outlook caducada.</summary>
    public const string SessionExpiredReason = "sesión de Outlook caducada";

    /// <summary>Motivo cuando la sesión de Outlook todavía no se ha comprobado.</summary>
    public const string UncheckedReason = "sesión sin comprobar";

    /// <summary>Motivo cuando Edge no permitió comprobar la sesión de Outlook.</summary>
    public const string BrowserFailureReason = "no se pudo comprobar la sesión en Edge";

    /// <summary>Motivo cuando el correo activo no tiene una contraseña utilizable en este perfil de Windows.</summary>
    public const string CredentialsUnavailableReason = "sin contraseña utilizable";

    /// <summary>Motivo cuando la validación de la sesión no terminó dentro del tope de espera.</summary>
    public const string NotFinishedReason = "comprobación sin terminar";

    /// <summary>S102: motivo gris cuando la comprobación headless encontró verificación en dos pasos.</summary>
    public const string VerificationRequiredReason = "requiere verificación en dos pasos";

    /// <summary>Tope de espera de la validación (R4-001, S69): el envío conserva su espera sin tope (§2.30 r4).</summary>
    public static readonly TimeSpan ValidationWaitLimit = TimeSpan.FromMinutes(2);

    private const string TargetKey = "email";

    private const string TargetName = "Correo";

    private readonly IOutlookSessionService _session;
    private readonly IOutlookProfileLock _profileLock;
    private readonly IAppConfigurationStore _configurationStore;
    private readonly TimeSpan _waitLimit;

    /// <param name="session">Motor de la sesión de Outlook: es quien valida de verdad la sesión por Edge.</param>
    /// <param name="profileLock">Arriendo del perfil: con una tanda de envío tomado, la comprobación lee el estado guardado.</param>
    /// <param name="configurationStore">Configuración local: acá vive la cuenta registrada de la sesión (S166).</param>
    /// <param name="waitLimit">Tope de espera de la validación; por omisión <see cref="ValidationWaitLimit"/>.</param>
    public OutlookSessionConnectionCheck(
        IOutlookSessionService session,
        IOutlookProfileLock profileLock,
        IAppConfigurationStore configurationStore,
        TimeSpan? waitLimit = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(profileLock);
        ArgumentNullException.ThrowIfNull(configurationStore);

        TimeSpan limit = waitLimit ?? ValidationWaitLimit;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(limit, TimeSpan.Zero);

        _session = session;
        _profileLock = profileLock;
        _configurationStore = configurationStore;
        _waitLimit = limit;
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

        // S71 (spec 0.33): cada línea del chequeo dice qué cuenta se está probando; nunca la contraseña.
        string account = AccountOf(settings);

        // El arriendo se toma sin esperar: si una tanda de envío tiene el perfil de Edge, la comprobación lee la
        // verdad guardada en la base y no abre un segundo navegador sobre la misma carpeta (S69). Tomado el
        // arriendo, se sostiene mientras dura la comprobación real: un envío que arranque mientras tanto espera.
        using IDisposable? lease = _profileLock.TryEnter();

        if (lease is null)
        {
            return await StoredState(settings, attemptedAt).ConfigureAwait(false);
        }

        // S172: la verificación automática con la sesión confirmada y vigente (ACTIVA, comprobada dentro de
        // la ventana del intervalo configurado y con la cuenta registrada igual a la configurada) lee el
        // estado guardado sin abrir Edge; la manual y la del envío nunca usan ese atajo.
        if (automaticCheck && await HasConfirmedFreshSessionAsync(settings, account, attemptedAt).ConfigureAwait(false))
        {
            return await StoredState(settings, attemptedAt).ConfigureAwait(false);
        }

        Stopwatch stopwatch = Stopwatch.StartNew();

        using CancellationTokenSource wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        wait.CancelAfter(_waitLimit);

        OutlookSessionResult result;

        try
        {
            result = await _session
                .EnsureSessionAsync(wait.Token, OutlookSessionMode.Validation)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (wait.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // La validación no terminó dentro del tope: el motor cerró Edge y soltó su compuerta, el arriendo del
            // perfil se suelta al salir, y la tarjeta informa que no se pudo comprobar en vez de bloquear el
            // rechequeo de cada dos minutos o la tanda de envío que espera el perfil (R4-001, S69).
            return await UncheckedWithSessionAccount(
                    attemptedAt,
                    NotFinishedReason,
                    $"Sin comprobar: la validación del correo de la cuenta {account} no terminó en {Minutes(_waitLimit)} " +
                    "y se canceló. Si Outlook pide verificación en dos pasos, complétala con «Comprobar conexión».",
                    account)
                .ConfigureAwait(false);
        }

        stopwatch.Stop();

        long duration = (long)Math.Round(stopwatch.Elapsed.TotalMilliseconds, MidpointRounding.AwayFromZero);

        // S166 (spec 0.61): la cuenta registrada de la sesión se lee después de la comprobación, así que si el
        // ingreso la dejó registrada con la configurada, el aviso de desajuste se apaga en la misma lectura.
        string? registered = await ReadRegisteredSessionAccountAsync(wait.Token, attemptedAt).ConfigureAwait(false);
        bool mismatch = IsSessionMismatch(registered, account);

        return ApplySessionAccount(result.Outcome switch
        {
            OutlookSessionOutcome.Active => ConnectionProbeResult.Online(
                TargetKey,
                TargetName,
                attemptedAt,
                duration,
                $"Responde: {LowerFirst(result.Message)} ({SessionAccountNote(registered, account)})."),
            OutlookSessionOutcome.Failed when result.FailedAttempts > 0 => ConnectionProbeResult.Offline(
                TargetKey,
                TargetName,
                attemptedAt,
                duration,
                SessionExpiredReason,
                $"No responde: sesión de Outlook caducada para la cuenta {account}. {result.Message}"),
            OutlookSessionOutcome.Failed => ConnectionProbeResult.Offline(
                TargetKey,
                TargetName,
                attemptedAt,
                duration,
                BrowserFailureReason,
                $"No responde: {LowerFirst(result.Message)} (cuenta {account})."),
            OutlookSessionOutcome.CredentialsUnavailable => ConnectionProbeResult.Unchecked(
                TargetKey,
                TargetName,
                attemptedAt,
                CredentialsUnavailableReason,
                $"Sin comprobar: {LowerFirst(result.Message)} (cuenta {account})."),
            OutlookSessionOutcome.VerificationRequired => ConnectionProbeResult.Unchecked(
                TargetKey,
                TargetName,
                attemptedAt,
                VerificationRequiredReason,
                $"Sin comprobar: la cuenta {account} requiere verificación en dos pasos de Outlook. " +
                "El envío de correos abrirá Edge para completarla."),
            _ => NotConfigured(attemptedAt),
        }, mismatch);
    }

    /// <summary>
    /// S172: la sesión guardada está confirmada y vigente cuando el estado es ACTIVA, se comprobó dentro de
    /// la ventana del intervalo configurado (el mismo que cubre el ciclo automático; sin valor se usa el
    /// confirmado por el spec, 2 minutos) y la cuenta registrada coincide con la configurada.
    /// </summary>
    private async Task<bool> HasConfirmedFreshSessionAsync(EmailSettings settings, string account, DateTimeOffset attemptedAt)
    {
        if (settings.SessionState is not EmailSessionState.ACTIVA
            || settings.SessionCheckedAtUtc is not DateTime checkedAtUtc)
        {
            return false;
        }

        ConfigurationDurationResult read = await _configurationStore
            .ReadDurationAsync(AppConfigurationKeys.AutoCheckMinutes, ConfigurationTimeUnit.Minutes)
            .ConfigureAwait(false);
        TimeSpan interval = read.Succeeded && read.Value is TimeSpan configured && configured > TimeSpan.Zero
            ? configured
            : TimeSpan.FromMinutes(2);

        if (DateTime.UtcNow - checkedAtUtc > interval)
        {
            return false;
        }

        string? registered = await ReadRegisteredSessionAccountAsync(CancellationToken.None, attemptedAt).ConfigureAwait(false);

        return OutlookSessionAccountRules.Matches(registered, account);
    }

    /// <summary>Sin correo activo no hay sesión que comprobar: no se abre el navegador.</summary>
    private static ConnectionProbeResult NotConfigured(DateTimeOffset attemptedAt) =>
        ConnectionProbeResult.Unchecked(
            TargetKey,
            TargetName,
            attemptedAt,
            NotConfiguredReason,
            "Sin comprobar: sin configurar. Falta el correo activo en Configuración.");

    /// <summary>Lectura pasiva del estado guardado: el camino de respaldo con el perfil tomado; informa cero.</summary>
    private async Task<ConnectionProbeResult> StoredState(EmailSettings settings, DateTimeOffset attemptedAt)
    {
        const long durationMilliseconds = 0;

        string account = AccountOf(settings);
        string? registered = await ReadRegisteredSessionAccountAsync(CancellationToken.None, attemptedAt).ConfigureAwait(false);

        if (settings.SessionState is not { } state)
        {
            return WithSessionAccount(
                ConnectionProbeResult.Unchecked(
                    TargetKey,
                    TargetName,
                    attemptedAt,
                    UncheckedReason,
                    $"Sin comprobar: la sesión de Outlook de la cuenta {account} todavía no se ha comprobado. " +
                    "Se comprueba al enviar correos."),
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
                    $"Responde: la sesión de Outlook está activa para la cuenta {account} (comprobada {When(settings)})."),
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

    /// <summary>La cuenta que se está probando, tal como la guarda Configuración (S71); nunca la contraseña.</summary>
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

    private static ConnectionProbeResult ApplySessionAccount(ConnectionProbeResult result, bool mismatch) =>
        result with { SessionAccountMismatch = mismatch };

    private ConnectionProbeResult WithSessionAccount(
        ConnectionProbeResult result,
        string? registered,
        string account) =>
        ApplySessionAccount(result, IsSessionMismatch(registered, account));

    private async Task<ConnectionProbeResult> UncheckedWithSessionAccount(
        DateTimeOffset attemptedAt,
        string reason,
        string message,
        string account)
    {
        string? registered = await ReadRegisteredSessionAccountAsync(CancellationToken.None, attemptedAt).ConfigureAwait(false);

        return WithSessionAccount(
            ConnectionProbeResult.Unchecked(TargetKey, TargetName, attemptedAt, reason, message),
            registered,
            account);
    }

    private async Task<string?> ReadRegisteredSessionAccountAsync(CancellationToken cancellationToken, DateTimeOffset attemptedAt)
    {
        try
        {
            ConfigurationReadResult<string> read = await _configurationStore
                .ReadTextAsync(AppConfigurationKeys.SessionAccount, cancellationToken)
                .ConfigureAwait(false);

            return read.Succeeded ? read.Value : null;
        }
        catch (OperationCanceledException)
        {
            throw;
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

    /// <summary>Tope legible: minutos desde un minuto, segundos por debajo, con singular y plural.</summary>
    private static string Minutes(TimeSpan limit)
    {
        if (limit >= TimeSpan.FromMinutes(1))
        {
            long minutes = (long)Math.Round(limit.TotalMinutes, MidpointRounding.AwayFromZero);
            return minutes == 1 ? "1 minuto" : minutes.ToString(CultureInfo.InvariantCulture) + " minutos";
        }

        long seconds = (long)Math.Round(limit.TotalSeconds, MidpointRounding.AwayFromZero);
        return seconds == 1 ? "1 segundo" : seconds.ToString(CultureInfo.InvariantCulture) + " segundos";
    }

    /// <summary>Pasa a minúscula sólo la primera letra, para encadenar el texto del motor sin tocar el resto.</summary>
    private static string LowerFirst(string text)
    {
        if (string.IsNullOrEmpty(text) || !char.IsLetter(text[0]))
        {
            return text;
        }

        return char.ToLower(text[0], CultureInfo.InvariantCulture) + text[1..];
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
