using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Application.Services;

/// <summary>§2.30 r57 (S180, spec 0.73): regla única del camino de sesión. Con la sesión activa de la cuenta
/// configurada todo corre en segundo plano; con cualquier otro estado —sesión ajena, pantalla de ingreso,
/// doble factor, pantalla sin reconocer— la aplicación pide confirmación con un modal, abre Edge VISIBLE y
/// espera sin tope de tiempo a que la persona inicie sesión a mano, preguntando con un botón cuando la página
/// ya es el buzón. La validación nunca abre ventana ni pregunta nada.</summary>
public sealed partial class OutlookSessionService : IOutlookSessionService, IOutlookSessionAccountReporter
{
    /// <summary>S180 (spec 0.73): título del modal que pide la confirmación antes de abrir Edge.</summary>
    public const string ManualSignInDialogTitle = "Iniciar sesión en Outlook";

    /// <summary>S180 (spec 0.73): cuerpo del modal de confirmación, textual del analista con su pulido.</summary>
    public const string ManualSignInDialogMessage =
        "La cuenta configurada aún no tiene la sesión iniciada en este equipo. Al continuar se abrirá una " +
        "ventana de Edge: inicia sesión allí con el correo configurado y confirma la verificación en dos pasos " +
        "si te la pide. La aplicación continúa sola cuando entres.";

    /// <summary>S180 (spec 0.73): las dos acciones del modal de confirmación.</summary>
    public const string ManualSignInConfirmLabel = "Continuar";
    public const string ManualSignInCancelLabel = "Cancelar";

    /// <summary>S180 (spec 0.73): el analista canceló el modal; no se abre nada.</summary>
    public const string ManualSignInCancelledMessage =
        "Se canceló el inicio de sesión; no se abrió la ventana del navegador.";

    /// <summary>S180 (spec 0.73): aviso visible mientras la ventana espera el ingreso manual.</summary>
    public const string ManualSignInWaitNotice =
        "Inicia sesión en la ventana de Edge con la cuenta configurada; la aplicación continúa sola en cuanto entres.";

    /// <summary>S180 (spec 0.73): la ventana se cerró antes de entrar; motivo claro, sin bucle ni reintento.</summary>
    public const string WindowClosedBeforeSignInMessage =
        "Se cerró la ventana de Outlook antes de iniciar sesión con la cuenta configurada.";

    /// <summary>S180 (spec 0.73): pregunta del botón de confirmación cuando la página ya es el buzón.</summary>
    public const string ManualSignInQuestionPrefix = "¿Ya iniciaste sesión con";

    /// <summary>S180 (spec 0.73): las dos acciones de la pregunta del buzón.</summary>
    public const string ManualSignInYesLabel = "Sí";
    public const string ManualSignInNoLabel = "No";

    /// <summary>S180 (spec 0.73): tras un «No», la espera vuelve a preguntar pasado este intervalo.</summary>
    internal static readonly TimeSpan ManualSignInReAskInterval = TimeSpan.FromSeconds(15);

    /// <summary>S180 (spec 0.73): cada cuánto se sondea la ventana mientras espera el ingreso manual.</summary>
    internal static readonly TimeSpan ManualSignInPollInterval = TimeSpan.FromSeconds(2);

    public const string TwoFactorNotice = // §2.30 r4: aviso exacto del doble factor
        "Outlook pide verificación en dos pasos: complétala en la ventana de Edge";
    public const string NotConfiguredMessage = // §2.9.3 r2
        "Para ingresar a Outlook debe configurar un correo en Configuración.";
    public const string UnavailableMessage = "No se pudo comprobar la sesión de Outlook en Edge.";
    public const string VerificationRequiredMessage = // S102: validación headless con 2FA pendiente
        "Outlook pide verificación en dos pasos: el envío de correos abrirá Edge para completarla.";

    /// <summary>S169 (spec 0.63): aviso del reintento visible del primer arranque. Informa lo que la
    /// aplicación ya hizo sola; nunca le pide una acción manual al analista.</summary>
    public const string WelcomeWindowNotice =
        "Edge se abrió con su pantalla de bienvenida y la aplicación la cerró sola; continúa el ingreso con el correo configurado.";

    /// <summary>S179 (spec 0.72): aviso en la bitácora de la sesión activa aceptada por la lectura de la
    /// página —con la cuenta configurada a la vista y sin cuenta registrada que la avale.</summary>
    public const string SessionAlreadyActiveWithConfiguredAccountNotice =
        "Sesión de Outlook: ya estaba activa con la cuenta configurada; se registra la cuenta de la sesión.";

    private readonly IEmailCredentialService _credentials;
    private readonly IAppConfigurationStore _configurationStore;
    private readonly IOutlookBrowserFactory _browserFactory;
    private readonly IConfirmationDialog? _confirmationDialog;
    private readonly ILogger<OutlookSessionService> _logger;
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private OutlookSessionStatus _status = OutlookSessionStatus.Idle;

    public OutlookSessionService(
        IEmailCredentialService credentials,
        IAppConfigurationStore configurationStore,
        IOutlookBrowserFactory browserFactory,
        IConfirmationDialog? confirmationDialog,
        ILogger<OutlookSessionService> logger)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(configurationStore);
        ArgumentNullException.ThrowIfNull(browserFactory);
        ArgumentNullException.ThrowIfNull(logger);
        _credentials = credentials;
        _configurationStore = configurationStore;
        _browserFactory = browserFactory;
        _confirmationDialog = confirmationDialog;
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
        if (string.IsNullOrWhiteSpace(login.Account))
        {
            return WithoutCredentials();
        }

        // S180 (spec 0.73): la contraseña deja de ser requisito del motor —el ingreso es manual en la ventana
        // de Edge, donde la persona la escribe—. Sigue viajando sólo en memoria y sólo para saneo de fallos.
        _recoveredFromFirstRun = false;
        try
        {
            return await RunAsync(login.Account, login.Password ?? string.Empty, mode, cancellationToken)
                .ConfigureAwait(false);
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
            return UnavailableOutcome(exception, login.Password ?? string.Empty);
        }
    }

    private async Task<OutlookSessionResult> RunAsync(
        string account,
        string password,
        OutlookSessionMode mode,
        CancellationToken cancellationToken)
    {
        string registered = await ReadRegisteredSessionAccountAsync(cancellationToken).ConfigureAwait(false);
        bool registeredOk = OutlookSessionAccountRules.Matches(registered, account);
        bool isValidation = mode == OutlookSessionMode.Validation;

        // S180 (spec 0.73): fuera de la validación y sin aval de la cuenta registrada, el modal de confirmación
        // aparece ANTES de abrir el navegador; si el analista cancela, no se abre nada.
        if (!isValidation && !registeredOk && !ConfirmManualSignIn())
        {
            return CancelledManualSignIn();
        }

        IOutlookBrowser browserResource = await OpenWithFirstRunRecoveryAsync(cancellationToken)
            .ConfigureAwait(false);
        await using IOutlookBrowser browser = browserResource;
        OutlookBrowserGate gate = await browser.InspectAsync(cancellationToken).ConfigureAwait(false);
        if (gate == OutlookBrowserGate.Unknown)
        {
            LogUnrecognizedScreen(browser, "al abrir Outlook");
        }

        if (gate == OutlookBrowserGate.SessionActive)
        {
            // S181: aunque la cuenta registrada coincida, si el buzón abierto muestra OTRO nombre de cuenta,
            // no se acepta a ciegas: sigue el camino manual (modal → ventana visible → ingreso).
            string? shownName = await ReadDisplayNameAsync(browser, cancellationToken).ConfigureAwait(false);
            bool shownIsOther = !string.IsNullOrWhiteSpace(shownName)
                && !OutlookSessionAccountRules.MatchesDisplayName(shownName, account);

            if (shownIsOther)
            {
                _logger.LogWarning(
                    "Sesión de Outlook: el buzón abierto no corresponde a la cuenta configurada (enmascarado como {Nombre:l}); no se usa esa sesión.",
                    OutlookSessionAccountRules.MaskEmails(shownName));
            }

            if (registeredOk && !shownIsOther)
            {
                // S166: la cuenta registrada es la configurada; la sesión del perfil propio se usa como está.
                SignedInAccount = registered.Trim();
                await WarnIfDomAccountDiffersAsync(browser, account, cancellationToken).ConfigureAwait(false);
                return await ActivateAsync(browser, 0, "La sesión de Outlook ya estaba activa.", cancellationToken)
                    .ConfigureAwait(false);
            }

            // S179 (spec 0.72): sin aval de la cuenta registrada, la página de Outlook decide — si muestra la
            // cuenta configurada, la sesión ya estaba activa con ella y se acepta, sin abrir ventana.
            OutlookSessionResult? accepted = await AcceptSessionShownForAccountAsync(
                browser, account, cancellationToken).ConfigureAwait(false);

            if (accepted is not null)
            {
                return accepted;
            }

            if (isValidation)
            {
                // S174/S180: la validación no abre ventana ni espera; con la sesión activa sin aval responde
                // de inmediato y cierra el navegador.
                return VerificationRequired();
            }
        }
        else if (isValidation)
        {
            // S174/S180: la validación nunca abre ventana ni espera; cualquier estado no listo se informa.
            return VerificationRequired();
        }
        else if (registeredOk)
        {
            // S180 (spec 0.73): la sesión no está —pantalla de ingreso, doble factor o pantalla sin
            // reconocer—: el modal pide la confirmación antes de abrir la ventana visible.
            if (!ConfirmManualSignIn())
            {
                return CancelledManualSignIn();
            }
        }

        // S180 (spec 0.73): camino manual — ventana visible, aviso y espera sin tope, con la detección por el
        // botón de confirmar cuando la página ya es el buzón. Sin aval registrado ya se confirmó al empezar.
        return await WaitVisibleForManualSignInAsync(browser, account, cancellationToken).ConfigureAwait(false);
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
    /// S180 (spec 0.73): muestra el modal de confirmación del ingreso manual —título, cuerpo y acciones
    /// «Continuar»/«Cancelar»—. El diálogo vive en Presentation y marshalea al hilo de la interfaz; sin
    /// diálogo disponible (las pruebas que no lo fijan) el camino continúa sin preguntar. Devuelve verdadero
    /// cuando el analista confirma; con la cancelación deja el aviso en la bitácora y el estado del motor.
    /// </summary>
    private bool ConfirmManualSignIn()
    {
        IConfirmationDialog? dialog = _confirmationDialog;

        if (dialog is null)
        {
            return true;
        }

        if (dialog.Confirm(ManualSignInDialogTitle, ManualSignInDialogMessage, ManualSignInConfirmLabel, ManualSignInCancelLabel))
        {
            return true;
        }

        _logger.LogWarning("Sesión de Outlook: {Motivo:l}", ManualSignInCancelledMessage);
        Publish(OutlookSessionPhase.Unavailable, ManualSignInCancelledMessage);

        return false;
    }

    /// <summary>S180 (spec 0.73): el resultado del analista que canceló el modal; nada se abrió ni se marcó.</summary>
    private OutlookSessionResult CancelledManualSignIn() =>
        new(OutlookSessionOutcome.Failed, 0, ManualSignInCancelledMessage);

    /// <summary>
    /// §2.30 r5 (S150): anota la sesión Activa. La cuenta que reporta el motor la fijan los caminos que saben
    /// a quién pertenece la sesión —el reuso de una sesión registrada, la aceptación por la página y la
    /// confirmación del analista en el camino manual—; acá no se lee el DOM para decidir.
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
