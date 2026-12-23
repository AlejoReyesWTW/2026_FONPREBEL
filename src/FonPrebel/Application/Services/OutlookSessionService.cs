using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Application.Services;

/// <summary>§2.30 r1-r6 (S67) y S102: sesión de Outlook por Edge con perfil propio; headless primero y visible
/// sólo para ingreso/2FA en modo envío (la validación nunca abre visible ni espera 2FA).</summary>
public sealed partial class OutlookSessionService : IOutlookSessionService, IOutlookSessionAccountReporter
{
    public const int MaxSignInAttempts = 2; // §2.30 r6: dos intentos como máximo

    /// <summary>§2.30 r27 (S150): aviso de sesión ajena; la cuenta ajena nunca se nombra en la bitácora.</summary>
    public const string ForeignSessionNotice =
        "La sesión de Outlook abierta es de otra cuenta: se descartó y se vuelve a ingresar con el correo configurado.";

    /// <summary>S166 (spec 0.61): aviso de sesión sin cuenta registrada; nunca se nombra una cuenta.</summary>
    public const string UnregisteredSessionNotice =
        "La aplicación no tiene registrada la cuenta de la sesión de su perfil de Edge: se descarta y se vuelve a ingresar con el correo configurado.";

    /// <summary>S166 (spec 0.61): aviso del reingreso pedido por el analista en Conexiones.</summary>
    public const string RenewSessionNotice =
        "Se descartó la sesión guardada de Outlook para volver a ingresar con el correo configurado.";

    /// <summary>S166 (spec 0.61): el descarte no dejó una pantalla de ingreso; no se puede entrar de nuevo.</summary>
    public const string SessionDiscardFailedMessage =
        "No se pudo descartar la sesión anterior de Outlook en el perfil propio; el envío de correos se detiene.";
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

    /// <summary>S169 (spec 0.63): aviso del reintento visible del primer arranque. Informa lo que la
    /// aplicación ya hizo sola; nunca le pide una acción manual al analista.</summary>
    public const string WelcomeWindowNotice =
        "Edge se abrió con su pantalla de bienvenida y la aplicación la cerró sola; continúa el ingreso con el correo configurado.";

    private readonly IEmailCredentialService _credentials;
    private readonly IAppConfigurationStore _configurationStore;
    private readonly IOutlookBrowserFactory _browserFactory;
    private readonly ILogger<OutlookSessionService> _logger;
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private OutlookSessionStatus _status = OutlookSessionStatus.Idle;

    public OutlookSessionService(
        IEmailCredentialService credentials,
        IAppConfigurationStore configurationStore,
        IOutlookBrowserFactory browserFactory,
        ILogger<OutlookSessionService> logger)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(configurationStore);
        ArgumentNullException.ThrowIfNull(browserFactory);
        ArgumentNullException.ThrowIfNull(logger);
        _credentials = credentials;
        _configurationStore = configurationStore;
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
        _recoveredFromFirstRun = false;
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
            // S168: el motivo corto y accionable llega a la tarjeta sólo cuando el mensaje de la excepción es
            // seguro; si no, queda el motivo de siempre como respaldo. El detalle va a la bitácora (§2.29 r3).
            return UnavailableOutcome(exception, password);
        }
    }

    private async Task<OutlookSessionResult> RunAsync(
        string account,
        string password,
        OutlookSessionMode mode,
        CancellationToken cancellationToken)
    {
        IOutlookBrowser browserResource = await OpenWithFirstRunRecoveryAsync(mode, cancellationToken)
            .ConfigureAwait(false);
        await using IOutlookBrowser browser = browserResource;
        OutlookBrowserGate gate = await browser.InspectAsync(cancellationToken).ConfigureAwait(false);
        if (gate == OutlookBrowserGate.Unknown)
        {
            LogUnrecognizedScreen(browser, "al abrir Outlook");
        }
        if (mode == OutlookSessionMode.Renew)
        {
            // S166: el reingreso pedido por el analista descarta la sesión guardada, sin mirar a quién pertenece.
            gate = await DiscardAndReopenAsync(browser, RenewSessionNotice, cancellationToken).ConfigureAwait(false);
        }
        else if (gate == OutlookBrowserGate.SessionActive)
        {
            string registered = await ReadRegisteredSessionAccountAsync(cancellationToken).ConfigureAwait(false);

            if (OutlookSessionAccountRules.Matches(registered, account))
            {
                // S166: la cuenta registrada es la configurada; la sesión del perfil propio se usa como está.
                SignedInAccount = registered.Trim();
                await WarnIfDomAccountDiffersAsync(browser, account, cancellationToken).ConfigureAwait(false);
                return await ActivateAsync(browser, 0, "La sesión de Outlook ya estaba activa.", cancellationToken)
                    .ConfigureAwait(false);
            }

            // S166: sin cuenta registrada, o con la registrada distinta de la configurada, la sesión no se
            // puede garantizar: se descarta y se vuelve a entrar con la cuenta configurada.
            bool hadRegisteredAccount = !string.IsNullOrWhiteSpace(registered);
            gate = await DiscardAndReopenAsync(
                    browser,
                    hadRegisteredAccount ? ForeignSessionNotice : UnregisteredSessionNotice,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (gate == OutlookBrowserGate.SessionActive)
        {
            // S166: tras el descarte la ventana sigue con una sesión abierta, no hay pantalla de ingreso.
            _logger.LogWarning(
                "Sesión de Outlook: el descarte no dejó una pantalla de ingreso; el envío de correos se detiene.");
            await MarkSessionAsync(EmailSessionState.CADUCADA, cancellationToken).ConfigureAwait(false);

            return new OutlookSessionResult(OutlookSessionOutcome.Failed, 0, SessionDiscardFailedMessage);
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
            await RegisterSignedInAccountAsync(account, cancellationToken).ConfigureAwait(false);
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
            await RegisterSignedInAccountAsync(account, cancellationToken).ConfigureAwait(false);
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
                await RegisterSignedInAccountAsync(account, cancellationToken).ConfigureAwait(false);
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
                    await RegisterSignedInAccountAsync(account, cancellationToken).ConfigureAwait(false);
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
    /// §2.30 r5 (S150): anota la sesión Activa. La cuenta que reporta el motor la fijan los caminos que saben
    /// a quién pertenece la sesión —el reuso de una sesión registrada y el registro tras un ingreso—; acá no
    /// se lee el DOM para decidir (S166).
    /// </summary>
    private async Task<OutlookSessionResult> ActivateAsync(
        IOutlookBrowser browser,
        int failedAttempts,
        string message,
        CancellationToken cancellationToken)
    {
        await MarkSessionAsync(EmailSessionState.ACTIVA, cancellationToken).ConfigureAwait(false);

        // S169 (spec 0.63): la sesión activa demuestra que el primer arranque quedó en pie; a partir
        // de acá todo vuelve a segundo plano.
        await MarkProfileInitializedAsync(cancellationToken).ConfigureAwait(false);

        if (_recoveredFromFirstRun)
        {
            message = $"{message} {WelcomeWindowNotice}";
        }

        return new OutlookSessionResult(OutlookSessionOutcome.Active, failedAttempts, message);
    }

}