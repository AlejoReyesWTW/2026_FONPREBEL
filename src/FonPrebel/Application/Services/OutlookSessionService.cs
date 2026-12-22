using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Application.Services;

/// <summary>§2.30 r1-r6 (S67) y S102: sesión de Outlook por Edge con perfil propio; headless primero y visible
/// sólo para ingreso/2FA en modo envío (la validación nunca abre visible ni espera 2FA).</summary>
public sealed class OutlookSessionService : IOutlookSessionService, IOutlookSessionAccountReporter
{
    public const int MaxSignInAttempts = 2; // §2.30 r6: dos intentos como máximo

    /// <summary>§2.30 r27 (S150): aviso de sesión ajena; la cuenta ajena nunca se nombra en la bitácora.</summary>
    public const string ForeignSessionNotice =
        "La sesión de Outlook abierta es de otra cuenta: se descartó y se vuelve a ingresar con el correo configurado.";
    public const string TwoFactorNotice = // §2.30 r4: aviso exacto del doble factor
        "Outlook pide verificación en dos pasos: complétala en la ventana de Edge";
    public const string NotConfiguredMessage = // §2.9.3 r2
        "Para ingresar a Outlook debe configurar un correo en Configuración.";
    public const string CredentialsUnavailableMessage =
        "El correo activo no tiene una contraseña utilizable: hay que escribirla de nuevo en Configuración.";
    public const string FailedMessage =
        "Outlook no quedó con la sesión activa después de dos intentos: el envío de correos se detiene.";
    public const string UnavailableMessage = "No se pudo comprobar la sesión de Outlook en Edge.";
    public const string VerificationRequiredMessage = // S102: validación headless con 2FA pendiente
        "Outlook pide verificación en dos pasos: el envío de correos abrirá Edge para completarla.";

    private readonly IEmailCredentialService _credentials;
    private readonly IOutlookBrowserFactory _browserFactory;
    private readonly ILogger<OutlookSessionService> _logger;
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private OutlookSessionStatus _status = OutlookSessionStatus.Idle;

    public OutlookSessionService(
        IEmailCredentialService credentials,
        IOutlookBrowserFactory browserFactory,
        ILogger<OutlookSessionService> logger)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(browserFactory);
        ArgumentNullException.ThrowIfNull(logger);
        _credentials = credentials;
        _browserFactory = browserFactory;
        _logger = logger;
    }

    public OutlookSessionStatus Status => Volatile.Read(ref _status);

    /// <inheritdoc />
    public string? SignedInAccount { get; private set; }

    public event EventHandler<OutlookSessionStatus>? StatusChanged;

    public async Task<OutlookSessionResult> EnsureSessionAsync(
        CancellationToken cancellationToken = default,
        OutlookSessionMode mode = OutlookSessionMode.Send)
    {
        // Sólo una comprobación de sesión corre a la vez: dos ventanas de Edge sobre el mismo perfil se estorban.
        await _sessionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await EnsureSessionAsyncCore(mode, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    private async Task<OutlookSessionResult> EnsureSessionAsyncCore(
        OutlookSessionMode mode,
        CancellationToken cancellationToken)
    {
        EmailLoginResult login = await _credentials.ReadActiveLoginAsync(cancellationToken).ConfigureAwait(false);
        if (!login.Succeeded || string.IsNullOrWhiteSpace(login.Account) || string.IsNullOrEmpty(login.Password))
        {
            return WithoutCredentials(login);
        }
        string account = login.Account;
        string password = login.Password;
        try
        {
            return await RunAsync(account, password, mode, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // §2.30: al cancelar se cierra el navegador y la cancelación sigue su camino; no es intento fallido.
            throw;
        }
        catch (Exception exception)
        {
            string detail = Sanitize(exception, password);
            // Nunca se pasa la excepción cruda a la bitácora: su mensaje puede traer la contraseña (§2.29 r3).
            _logger.LogError(
                "No se pudo comprobar la sesión de Outlook en Edge ({Tipo:l}): {Motivo:l}",
                exception.GetType().Name,
                detail);
            Publish(OutlookSessionPhase.Unavailable, UnavailableMessage);
            return new OutlookSessionResult(OutlookSessionOutcome.Failed, 0, UnavailableMessage);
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

    private async Task<OutlookSessionResult> RunAsync(
        string account,
        string password,
        OutlookSessionMode mode,
        CancellationToken cancellationToken)
    {
        await using IOutlookBrowser browser = _browserFactory.Create();
        Publish(OutlookSessionPhase.Checking, "Comprobando la sesión de Outlook en Edge.");
        await browser.OpenAsync(cancellationToken, headless: true).ConfigureAwait(false);
        OutlookBrowserGate gate = await browser.InspectAsync(cancellationToken).ConfigureAwait(false);
        if (gate == OutlookBrowserGate.Unknown)
        {
            LogUnrecognizedScreen(browser, "al abrir Outlook");
        }
        if (gate == OutlookBrowserGate.SessionActive)
        {
            SignedInAccount = await browser.GetSignedInAccountAsync(cancellationToken).ConfigureAwait(false);
            if (!OutlookSessionAccountRules.IsForeign(SignedInAccount, account))
            {
                _logger.LogInformation(
                    "Ingreso a Outlook: la ventana de Edge ya tenía la sesión iniciada; no hizo falta teclear la contraseña.");
                return await ActivateAsync(browser, 0, "La sesión de Outlook ya estaba activa.", cancellationToken)
                    .ConfigureAwait(false);
            }
            // §2.30 r27 (S150): la sesión guardada en el perfil propio es de otra cuenta: se descarta y se vuelve
            // a entrar con la cuenta configurada, con el mismo ingreso, 2FA y reintentos de siempre.
            _logger.LogWarning("{Aviso:l}", ForeignSessionNotice);
            Publish(OutlookSessionPhase.Checking, ForeignSessionNotice);
            await browser.DiscardSessionAsync(cancellationToken).ConfigureAwait(false);
            SignedInAccount = null;
            await browser.OpenAsync(cancellationToken, headless: true).ConfigureAwait(false);
            gate = await browser.InspectAsync(cancellationToken).ConfigureAwait(false);
        }
        if (mode == OutlookSessionMode.Validation)
        {
            return gate == OutlookBrowserGate.TwoFactorRequired
                ? VerificationRequired()
                : await SignInAsync(browser, account, password, 0, visible: false, cancellationToken)
                    .ConfigureAwait(false);
        }
        if (gate == OutlookBrowserGate.TwoFactorRequired)
        {
            await ReopenVisibleAsync(browser, cancellationToken).ConfigureAwait(false);
            if (await WaitForTwoFactorAsync(browser, cancellationToken).ConfigureAwait(false))
            {
                return await ActivateAsync(
                        browser, 0, "La sesión de Outlook quedó activa después de la verificación en dos pasos.",
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            return await SignInAsync(browser, account, password, 0, visible: true, cancellationToken)
                .ConfigureAwait(false);
        }
        if (gate == OutlookBrowserGate.Unknown)
        {
            await ReopenVisibleAsync(browser, cancellationToken).ConfigureAwait(false);
            return await SignInAsync(browser, account, password, 0, visible: true, cancellationToken)
                .ConfigureAwait(false);
        }
        // Modo envío con pantalla de ingreso: se prueba primero en headless con las credenciales guardadas.
        OutlookSignInOutcome outcome = await SignInAttemptAsync(browser, account, password, 1, cancellationToken)
            .ConfigureAwait(false);
        if (outcome == OutlookSignInOutcome.SignedIn)
        {
            LogSignedIn(1);
            return await ActivateAsync(browser, 0, "La sesión de Outlook quedó activa.", cancellationToken)
                .ConfigureAwait(false);
        }
        await ReopenVisibleAsync(browser, cancellationToken).ConfigureAwait(false);
        if (outcome == OutlookSignInOutcome.TwoFactorRequired)
        {
            return await WaitVisibleTwoFactorAfterSignInAsync(browser, account, password, 0, cancellationToken)
                .ConfigureAwait(false);
        }
        LogRejectedAttempt(browser, 1);
        return await SignInAsync(browser, account, password, 1, visible: true, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<OutlookSessionResult> WaitVisibleTwoFactorAfterSignInAsync(
        IOutlookBrowser browser,
        string account,
        string password,
        int failedAttempts,
        CancellationToken cancellationToken)
    {
        if (await WaitForTwoFactorAsync(browser, cancellationToken).ConfigureAwait(false))
        {
            return await ActivateAsync(
                    browser, failedAttempts, "La sesión de Outlook quedó activa después de la verificación en dos pasos.",
                    cancellationToken)
                .ConfigureAwait(false);
        }
        _logger.LogWarning(
            "Ingreso a Outlook: intento {Intento} de {Total} fallido — la verificación en dos pasos " +
            "terminó sin una sesión activa.",
            failedAttempts + 1, MaxSignInAttempts);
        return await SignInAsync(browser, account, password, failedAttempts + 1, visible: true, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<OutlookSessionResult> SignInAsync(
        IOutlookBrowser browser,
        string account,
        string password,
        int failedAttempts,
        bool visible,
        CancellationToken cancellationToken)
    {
        while (failedAttempts < MaxSignInAttempts)
        {
            int attempt = failedAttempts + 1;
            OutlookSignInOutcome outcome = await SignInAttemptAsync(browser, account, password, attempt, cancellationToken)
                .ConfigureAwait(false);
            if (outcome == OutlookSignInOutcome.SignedIn)
            {
                LogSignedIn(attempt);
                return await ActivateAsync(browser, failedAttempts, "La sesión de Outlook quedó activa.", cancellationToken)
                    .ConfigureAwait(false);
            }
            if (outcome == OutlookSignInOutcome.TwoFactorRequired)
            {
                if (!visible)
                {
                    return VerificationRequired();
                }
                if (await WaitForTwoFactorAsync(browser, cancellationToken).ConfigureAwait(false))
                {
                    return await ActivateAsync(
                            browser, failedAttempts, "La sesión de Outlook quedó activa después de la verificación en dos pasos.",
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                _logger.LogWarning(
                    "Ingreso a Outlook: intento {Intento} de {Total} fallido — la verificación en dos pasos " +
                    "terminó sin una sesión activa.",
                    attempt, MaxSignInAttempts);
                failedAttempts++;
                continue;
            }
            LogRejectedAttempt(browser, attempt);
            failedAttempts++;
        }
        return await FailTwoAttemptsAsync(browser, failedAttempts, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OutlookSignInOutcome> SignInAttemptAsync(
        IOutlookBrowser browser,
        string account,
        string password,
        int attempt,
        CancellationToken cancellationToken)
    {
        Publish(OutlookSessionPhase.SigningIn, $"Ingresando a Outlook: intento {attempt} de {MaxSignInAttempts}.");
        _logger.LogInformation("Ingreso a Outlook: intento {Intento} de {Total}.", attempt, MaxSignInAttempts);
        return await browser.SignInAsync(account, password, cancellationToken).ConfigureAwait(false);
    }

    private void LogSignedIn(int attempt) =>
        _logger.LogInformation(
            "Ingreso a Outlook: intento {Intento} de {Total} con resultado correcto; la sesión quedó activa.", attempt, MaxSignInAttempts);

    private void LogRejectedAttempt(IOutlookBrowser browser, int attempt)
    {
        _logger.LogWarning(
            "Ingreso a Outlook: intento {Intento} de {Total} fallido — Outlook no aceptó las credenciales y " +
            "no quedó una sesión activa.",
            attempt, MaxSignInAttempts);
        LogUnrecognizedScreen(browser, $"intento {attempt} sin sesión activa");
    }

    private OutlookSessionResult VerificationRequired()
    {
        _logger.LogWarning(
            "Ingreso a Outlook: la comprobación en segundo plano encontró verificación en dos pasos; " +
            "no se abre la ventana ni se espera.");
        Publish(OutlookSessionPhase.Unavailable, VerificationRequiredMessage);
        return new OutlookSessionResult(OutlookSessionOutcome.VerificationRequired, 0, VerificationRequiredMessage);
    }

    private static async Task ReopenVisibleAsync(IOutlookBrowser browser, CancellationToken cancellationToken)
    {
        await browser.DisposeAsync().ConfigureAwait(false);
        await browser.OpenAsync(cancellationToken, headless: false).ConfigureAwait(false);
    }

    private async Task<OutlookSessionResult> FailTwoAttemptsAsync(
        IOutlookBrowser browser,
        int failedAttempts,
        CancellationToken cancellationToken)
    {
        LogUnrecognizedScreen(browser, "dos intentos fallidos");
        await MarkSessionAsync(EmailSessionState.CADUCADA, cancellationToken).ConfigureAwait(false);
        _logger.LogWarning(
            "Ingreso a Outlook: dos intentos fallidos; la sesión queda Caducada y el envío de correos se detiene.");
        return new OutlookSessionResult(OutlookSessionOutcome.Failed, failedAttempts, FailedMessage);
    }

    private async Task<bool> WaitForTwoFactorAsync(IOutlookBrowser browser, CancellationToken cancellationToken)
    {
        _logger.LogWarning(
            "{Aviso:l}. La corrida espera sin tope de tiempo hasta que se complete o se cancele.",
            TwoFactorNotice);
        Publish(OutlookSessionPhase.TwoFactorPending, TwoFactorNotice);
        bool active = await browser.WaitForSessionAsync(cancellationToken).ConfigureAwait(false);
        if (active)
        {
            _logger.LogInformation(
                "Verificación en dos pasos completada por el analista: la sesión de Outlook quedó activa.");
            return true;
        }
        _logger.LogWarning("La verificación en dos pasos terminó sin una sesión activa en Outlook.");
        LogUnrecognizedScreen(browser, "la verificación en dos pasos terminó sin sesión activa");
        return false;
    }

    private void LogUnrecognizedScreen(IOutlookBrowser browser, string context)
    {
        if (browser is IOutlookScreenDiagnostics { LastScreen: { } screen })
        {
            _logger.LogWarning(
                "Pantalla de Outlook no reconocida: título «{Titulo:l}», dirección {Direccion:l} (estado {Estado:l}; {Contexto:l}).",
                screen.Title, screen.Url, screen.StateLabel, context);
        }
    }

    /// <summary>
    /// §2.30 r5 y r29 (S150): anota la sesión Activa y deja reportada la cuenta que la sesión dice tener; si no se
    /// puede leer con certeza queda desconocida y nunca se supone la configurada.
    /// </summary>
    private async Task<OutlookSessionResult> ActivateAsync(
        IOutlookBrowser browser,
        int failedAttempts,
        string message,
        CancellationToken cancellationToken)
    {
        SignedInAccount = await browser.GetSignedInAccountAsync(cancellationToken).ConfigureAwait(false);
        await MarkSessionAsync(EmailSessionState.ACTIVA, cancellationToken).ConfigureAwait(false);
        return new OutlookSessionResult(OutlookSessionOutcome.Active, failedAttempts, message);
    }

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

    private void Publish(OutlookSessionPhase phase, string message)
    {
        OutlookSessionStatus status = new(phase, message, DateTime.UtcNow);
        Volatile.Write(ref _status, status);
        StatusChanged?.Invoke(this, status);
    }

    private static string Sanitize(Exception exception, string password)
    {
        string message = exception.Message;
        return string.IsNullOrEmpty(password)
            ? message
            : message.Replace(password, "***", StringComparison.Ordinal);
    }
}
