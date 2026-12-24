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

    /// <summary>S166 (spec 0.61): el descarte no dejó una pantalla de ingreso; no se puede entrar de nuevo.
    /// S177 (spec 0.70): desde la 0.70 este camino ya no se rinde — primero cierra la sesión de Microsoft;
    /// el texto queda para el historial del diagnóstico de la 0.68/0.69.</summary>
    public const string SessionDiscardFailedMessage =
        "No se pudo descartar la sesión anterior de Outlook en el perfil propio; el envío de correos se detiene.";

    /// <summary>S177 (spec 0.70): aviso corto del cierre de sesión de Microsoft que sí se pudo hacer.</summary>
    public const string MicrosoftSignOutNotice =
        "Se cerró la sesión de Microsoft y se volvió a abrir Outlook para ingresar con el correo configurado.";

    /// <summary>S177 (spec 0.70): el cierre de sesión de Microsoft no se pudo hacer —por ejemplo un fallo de red—; no se esconde.</summary>
    public const string MicrosoftSignOutFailedMessage =
        "La sesión de Microsoft no se pudo cerrar en el navegador; el envío de correos se detiene.";

    /// <summary>
    /// S177 (spec 0.70): aun después de cerrar la sesión de Microsoft, la sesión de Windows del equipo volvió
    /// a abrir el buzón. Motivo final honesto, con el diagnóstico «Se vio: …» de acompañe.
    /// </summary>
    public const string WindowsSsoSessionMessage =
        "La sesión de Outlook la abre la cuenta de Windows de este equipo (SSO); hay que cerrar esa sesión en Outlook "
        + "o usar una cuenta de Windows que no la tenga. El envío de correos se detiene.";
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

    /// <summary>
    /// S174 (spec 0.67): qué se vio en la ventana la última vez que la pantalla quedó sin reconocer en esta
    /// operación —título, dominio y control visto—. Vacío cuando ninguna pantalla quedó sin reconocer; es
    /// lo que acompaña al motivo del fallo en la bitácora y en el mini-log.
    /// </summary>
    private string _screenSeen = string.Empty;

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
        _screenSeen = string.Empty;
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
            // S177 (spec 0.70): tras el descarte el buzón puede volver a abrirse solo —la cuenta de Windows
            // del equipo firma a Microsoft a callada (SSO/WAM) y lo hace incluso con el perfil recién
            // borrado—. En vez de rendirse, se cierra la sesión de Microsoft desde el navegador (una sola
            // vez) y se vuelve a mirar la pantalla; sólo si la sesión sigue apareciendo se detiene, con el
            // diagnóstico honesto. S175 (spec 0.68): el diagnóstico dice qué se vio —título enmascarado,
            // sólo el dominio y el primer control reconocible— y acompaña al motivo que llega al mini-log.
            LogDiscardScreen(browser);

            OutlookBrowserGate? afterSignOut = await SignOutMicrosoftOnceAsync(browser, cancellationToken)
                .ConfigureAwait(false);

            if (afterSignOut is null)
            {
                // S177: el cierre no se pudo hacer —por ejemplo un fallo de red—; no se esconde: el motivo
                // lo dice y conserva el diagnóstico de lo que se vio.
                await MarkSessionAsync(EmailSessionState.CADUCADA, cancellationToken).ConfigureAwait(false);

                return new OutlookSessionResult(
                    OutlookSessionOutcome.Failed,
                    0,
                    AppendScreenSeen(MicrosoftSignOutFailedMessage));
            }

            if (afterSignOut.Value == OutlookBrowserGate.SessionActive)
            {
                // S177: aun después del cierre, la sesión de Windows volvió a abrir el buzón. Un solo
                // intento, sin vueltas infinitas: se para con el diagnóstico honesto y con lo que se vio.
                LogDiscardScreen(browser);
                _logger.LogWarning("Sesión de Outlook: {Motivo:l}", WindowsSsoSessionMessage);
                await MarkSessionAsync(EmailSessionState.CADUCADA, cancellationToken).ConfigureAwait(false);

                return new OutlookSessionResult(
                    OutlookSessionOutcome.Failed,
                    0,
                    AppendScreenSeen(WindowsSsoSessionMessage));
            }

            gate = afterSignOut.Value;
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

    private void LogUnrecognizedScreen(IOutlookBrowser browser, string context)
    {
        if (browser is IOutlookScreenDiagnostics { LastScreen: { } screen })
        {
            // S174 (spec 0.67): cuando la pantalla quedó sin reconocer, la bitácora dice además qué se vio
            // —título, sólo el dominio y el primer control reconocible— de forma corta y sin datos sensibles.
            // El título queda enmascarado (ningún correo completo en la bitácora, como S166).
            string maskedTitle = OutlookSessionAccountRules.MaskEmails(screen.Title);
            string seen = screen.Gate == OutlookBrowserGate.Unknown
                ? PlaywrightOutlookBrowser.DescribeSeenScreen(
                    screen.Title,
                    screen.Url,
                    screen.Labels.Count > 0 ? screen.Labels[0] : null)
                : string.Empty;

            if (seen.Length > 0)
            {
                _screenSeen = seen;

                _logger.LogWarning(
                    "Pantalla de Outlook no reconocida: título «{Titulo:l}», dirección {Direccion:l} (estado {Estado:l}; {Contexto:l}); se vio {Visto:l}.",
                    maskedTitle, screen.Url, screen.StateLabel, context, seen);

                return;
            }

            _logger.LogWarning(
                "Pantalla de Outlook no reconocida: título «{Titulo:l}», dirección {Direccion:l} (estado {Estado:l}; {Contexto:l}).",
                maskedTitle, screen.Url, screen.StateLabel, context);
        }
    }

    /// <summary>
    /// S174 (spec 0.67): el motivo del fallo llega acompañado de qué se vio en la ventana cuando alguna
    /// pantalla quedó sin reconocer, para que el analista pueda decir qué hay delante sin idas y venidas.
    /// </summary>
    private string AppendScreenSeen(string message) =>
        _screenSeen.Length == 0 ? message : $"{message} Se vio: {_screenSeen}.";

    /// <summary>
    /// S175 (spec 0.68): cuando después del descarte la ventana sigue con una sesión abierta —no quedó una
    /// pantalla de ingreso—, la bitácora dice qué se vio, en el mismo formato corto y seguro del diagnóstico
    /// de S174 (título enmascarado, sólo el dominio y el primer control reconocible, o «ninguno de los
    /// marcadores esperados»), y ese texto acompaña al motivo que llega al mini-log de la tarjeta.
    /// </summary>
    private void LogDiscardScreen(IOutlookBrowser browser)
    {
        if (browser is IOutlookScreenDiagnostics { LastScreen: { } screen })
        {
            _screenSeen = PlaywrightOutlookBrowser.DescribeSeenScreen(
                screen.Title,
                screen.Url,
                screen.Labels.Count > 0 ? screen.Labels[0] : null);

            _logger.LogWarning(
                "Pantalla de Outlook tras el descarte: título «{Titulo:l}», dirección {Direccion:l} (estado {Estado:l}); se vio {Visto:l}.",
                OutlookSessionAccountRules.MaskEmails(screen.Title),
                screen.Url,
                screen.StateLabel,
                _screenSeen);
        }
    }

    /// <summary>
    /// S177 (spec 0.70): cierra la sesión de Microsoft —no la del perfil de Edge— una sola vez por operación,
    /// para romper la firma silenciosa de la cuenta de Windows (SSO/WAM) que vuelve a abrir el buzón después
    /// del descarte. Devuelve el estado de la pantalla al volver a Outlook, o nulo cuando el cierre no se pudo
    /// hacer (por ejemplo un fallo de red): el motivo lo dice y no se esconde. Nunca reintenta: un solo cierre.
    /// </summary>
    private async Task<OutlookBrowserGate?> SignOutMicrosoftOnceAsync(
        IOutlookBrowser browser,
        CancellationToken cancellationToken)
    {
        if (browser is not IOutlookMicrosoftSignOut signOut)
        {
            return null;
        }

        OutlookBrowserGate? gate = await signOut.SignOutMicrosoftAsync(cancellationToken).ConfigureAwait(false);

        if (gate is null)
        {
            _logger.LogWarning("Sesión de Outlook: {Motivo:l}", MicrosoftSignOutFailedMessage);

            return null;
        }

        _logger.LogWarning("{Aviso:l}", MicrosoftSignOutNotice);
        Publish(OutlookSessionPhase.Checking, MicrosoftSignOutNotice);

        return gate;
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