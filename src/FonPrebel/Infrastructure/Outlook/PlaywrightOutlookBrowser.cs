using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.FileStorage;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// §2.30 r1-r2 (spec 0.31, S67): fábrica del navegador de la trampilla. Cada comprobación de sesión recibe un
/// navegador nuevo que usa el perfil propio de la aplicación
/// (<see cref="AppPaths.OutlookProfileDirectory"/>), el mismo entre corridas y reinicios.
/// </summary>
public sealed class PlaywrightOutlookBrowserFactory : IOutlookBrowserFactory
{
    private readonly AppPaths _paths;

    public PlaywrightOutlookBrowserFactory(AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        _paths = paths;
    }

    /// <inheritdoc />
    public IOutlookBrowser Create() => new PlaywrightOutlookBrowser(_paths.OutlookProfileDirectory);
}

/// <summary>
/// §2.30 r1-r4 (spec 0.31, S67): el único archivo con Playwright del correo. Abre <b>Microsoft Edge</b> con el
/// Edge instalado en la máquina (canal <c>msedge</c>; nunca se descarga un navegador), en una ventana visible y
/// con el perfil persistente de la aplicación, navega a Outlook web, reconoce el ingreso, el doble factor y el
/// buzón, y completa cuenta y contraseña.
/// </summary>
/// <remarks>
/// <para>
/// Los selectores de Outlook cambian con el idioma y con el flujo de Microsoft, así que cada paso tiene varios
/// candidatos y se prueban en orden: primero los identificadores estables del flujo de Microsoft, después los
/// atributos del campo y por último los textos en español y en inglés. Ninguna prueba de la suite abre esta
/// clase: el motor de sesión se prueba con un doble de <see cref="IOutlookBrowser"/>.
/// </para>
/// <para>
/// El código de verificación en dos pasos <b>no</b> pasa por aquí: la aplicación sólo mira si la pantalla de
/// doble factor está visible, avisa al analista y espera sin tope de tiempo a que la sesión quede activa
/// (§2.30 r4). La contraseña se escribe en el campo y no se registra en ningún lado (§2.29 r3).
/// </para>
/// </remarks>
public sealed partial class PlaywrightOutlookBrowser : IOutlookBrowser, IOutlookScreenDiagnostics
{
    /// <summary>Bandeja de entrada de Outlook web; el perfil persistente conserva la sesión que la abra.</summary>
    public const string OutlookMailUrl = "https://outlook.cloud.microsoft/mail/";

    /// <summary>Canal de Edge instalado (§2.30 r1): no se descarga ni se usa otro navegador.</summary>
    public const string EdgeChannel = "msedge";

    /// <summary>Cada cuánto se mira la ventana mientras se espera un paso de Outlook.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>Espera máxima de un paso de la página (campo de contraseña o resultado del ingreso).</summary>
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);

    // Campo de la cuenta. El flujo nuevo usa #i0116 / name="loginfmt" y el clásico un campo de correo.
    private static readonly string[] AccountFields =
    [
        "#i0116",
        "input[name=\"loginfmt\"]",
        "input[type=\"email\"]",
        "input[name=\"username\"]",
    ];

    // Botón para pasar de la cuenta a la contraseña y para enviar el ingreso: «Siguiente» / «Next» / «Iniciar
    // sesión» / «Sign in». El identificador #idSIButton9 es el mismo en las dos pantallas del flujo de Microsoft.
    private static readonly string[] NextButtons =
    [
        "#idSIButton9",
        "input[type=\"submit\"]",
        "button[type=\"submit\"]",
    ];

    // Campo de la contraseña: #i0118 en el flujo nuevo, name="passwd" en el clásico. Es el único que recibe el
    // secreto y nunca se lee de vuelta.
    private static readonly string[] PasswordFields =
    [
        "#i0118",
        "input[name=\"passwd\"]",
        "input[type=\"password\"]",
    ];

    // Buzón de Outlook web: la sesión está activa cuando se ve la bandeja y no hay ingreso de por medio.
    private static readonly string[] MailboxMarkers =
    [
        "[data-app-section=\"MailModule\"]",
        "#MailRoot",
        "[aria-label=\"Bandeja de entrada\"]",
        "[aria-label=\"Inbox\"]",
        "[aria-label=\"Nuevo correo\"]",
        "[aria-label=\"New mail\"]",
    ];

    private readonly string _profileDirectory;
    private readonly IOutlookEdgeProcessSource _edgeProcesses;
    private readonly IOutlookProfileWindowCleaner _orphanWindows;
    private IPlaywright? _playwright;
    private IBrowserContext? _context;
    private IPage? _page;

    /// <param name="profileDirectory">Carpeta del perfil propio de Edge (§2.30 r2).</param>
    /// <param name="edgeProcesses">
    /// Fuente de los procesos de Edge del equipo, para el cierre de ventanas huérfanas del perfil (S168) y
    /// la clasificación del motivo cuando Edge no abre. Las pruebas pasan un doble; por omisión, la real.
    /// </param>
    public PlaywrightOutlookBrowser(string profileDirectory, IOutlookEdgeProcessSource? edgeProcesses = null)
    {
        if (string.IsNullOrWhiteSpace(profileDirectory))
        {
            throw new ArgumentException("El perfil de Edge no puede estar vacío.", nameof(profileDirectory));
        }

        _profileDirectory = profileDirectory;
        _edgeProcesses = edgeProcesses ?? new WindowsOutlookEdgeProcessSource();
        _orphanWindows = new OutlookProfileWindowCleaner(_edgeProcesses);
    }

    /// <inheritdoc />
    public async Task OpenAsync(CancellationToken cancellationToken = default, bool headless = false)
    {
        Directory.CreateDirectory(_profileDirectory);

        // S172: la apertura cierra primero el contexto anterior con su cierre normal (el reingreso y el
        // descarte vuelven a abrir Edge sobre el mismo objeto): sin esto, cada re-apertura dejaba el Edge
        // anterior vivo y el limpiador de huérfanas terminaba cerrando la ventana viva de la propia app.
        await ClosePreviousContextAsync().ConfigureAwait(false);

        _playwright ??= PlaywrightOverride ?? await Playwright.CreateAsync().WaitAsync(cancellationToken).ConfigureAwait(false);

        // S169 (spec 0.63): antes de lanzar Edge, el perfil propio se inicializa si todavía no lo
        // está: la pre-semilla evita la importación de bienvenida del primer arranque (el
        // exitCode=21 que moría al instante en headless). Un perfil ya usado jamás se toca.
        EdgeProfileInitializer.Initialize(_profileDirectory);

        // S168: antes de lanzar Edge se cierran las ventanas huérfanas de una corrida anterior que usen el
        // perfil propio. Chromium no admite dos instancias sobre la misma carpeta: si queda una viva, el
        // lanzamiento muere al instante y la comprobación responde «no se pudo comprobar» en milisegundos.
        // Sólo se tocan los procesos del perfil de la aplicación; el Edge personal del analista nunca.
        CloseOrphanEdgeWindows();

        try
        {
            _context = await _playwright.Chromium
                .LaunchPersistentContextAsync(_profileDirectory, LaunchOptions(headless))
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            // S168: el fallo de la apertura viaja con el motivo corto y accionable de la tarjeta (sin rutas
            // ni correos); la excepción original queda como detalle técnico en la bitácora de errores.
            throw new OutlookEdgeLaunchFailure(
                OutlookSessionFailureReason.Describe(exception, _profileDirectory, _edgeProcesses),
                exception);
        }

        _page = _context.Pages.Count > 0
            ? _context.Pages[0]
            : await _context.NewPageAsync().WaitAsync(cancellationToken).ConfigureAwait(false);

        await _page
            .GotoAsync(OutlookMailUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded })
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);

        // S169 (spec 0.63): si aun así Edge muestra su pantalla de bienvenida/importación, la aplicación
        // la cierra sola y sigue; si el botón no está, continúa igual: nunca queda esperando a una persona.
        await TryDismissWelcomeScreenAsync(cancellationToken).ConfigureAwait(false);

        // La página de Outlook termina de armarse después de cargar: se espera a que diga algo reconocible.
        await WaitForGateAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OutlookBrowserGate> InspectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // El orden importa: el doble factor puede convivir con el campo de la cuenta, y el buzón nunca se
        // mira antes que el ingreso. La «Selección de la cuenta» (§2.30 r16) también es ingreso: no trae
        // campo de correo, sólo azulejos y «Usar otra cuenta».
        bool twoFactor = await AnyVisibleAsync(OutlookScreenMarkers.TwoFactorMarkers).ConfigureAwait(false);
        bool login = !twoFactor
            && (await AnyVisibleAsync(AccountFields).ConfigureAwait(false)
                || await AnyVisibleAsync(PasswordFields).ConfigureAwait(false)
                || await AnyVisibleAsync(OutlookAccountChooser.PageSelectors).ConfigureAwait(false));
        // S78 (T26): en un host de Outlook web sin pantalla de ingreso la sesión está activa aunque el DOM
        // real de la bandeja no coincida con los marcadores; los marcadores quedan como camino rápido.
        bool mailbox = !twoFactor && !login
            && (await AnyVisibleAsync(MailboxMarkers).ConfigureAwait(false)
                || OutlookScreenMarkers.IsMailboxHost(RequirePage().Url));

        OutlookBrowserGate gate = OutlookScreenMarkers.ClassifyScreen(twoFactor, login, mailbox);
        await RecordLastScreenAsync(gate).ConfigureAwait(false);

        return gate;
    }

    /// <inheritdoc />
    public async Task<OutlookSignInOutcome> SignInAsync(
        string account,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrEmpty(password))
        {
            return OutlookSignInOutcome.Rejected;
        }

        // Paso 0 (§2.30 r16): en la «Selección de la cuenta» se pulsa «Usar otra cuenta» y sigue el ingreso.
        if (!await TryLeaveAccountChooserAsync(cancellationToken).ConfigureAwait(false))
        {
            return OutlookSignInOutcome.Rejected;
        }

        // Paso 1: la cuenta, si el formulario la está pidiendo. Después de escribirla se pulsa «Siguiente».
        if (await FillFirstVisibleAsync(AccountFields, account).ConfigureAwait(false))
        {
            await ClickFirstVisibleAsync(NextButtons).ConfigureAwait(false);
            await WaitForAnyVisibleAsync(PasswordFields, cancellationToken).ConfigureAwait(false);
        }

        // Paso 2: la contraseña. Se escribe en la ventana y no se registra ni se devuelve nunca (§2.29 r3).
        if (await FillFirstVisibleAsync(PasswordFields, password).ConfigureAwait(false))
        {
            await ClickFirstVisibleAsync(NextButtons).ConfigureAwait(false);
        }

        // Paso 3: el resultado. Outlook puede tardar en mostrar el buzón o el pedido de doble factor.
        OutlookBrowserGate gate = await WaitForGateAsync(cancellationToken).ConfigureAwait(false);

        return gate switch
        {
            OutlookBrowserGate.TwoFactorRequired => OutlookSignInOutcome.TwoFactorRequired,
            OutlookBrowserGate.SessionActive => OutlookSignInOutcome.SignedIn,
            _ => OutlookSignInOutcome.Rejected,
        };
    }

    /// <inheritdoc />
    public async Task<bool> WaitForSessionAsync(CancellationToken cancellationToken = default)
    {
        // §2.30 r4: la espera no tiene tope de tiempo. El bucle sólo sale cuando la sesión queda activa, cuando
        // Outlook vuelve a pedir el ingreso en dos lecturas seguidas (el doble factor no se completó) o cuando
        // se cancela la corrida.
        int consecutiveLogin = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // §2.30 r4 (S74): si después de la verificación aparece «¿Mantener la sesión iniciada?», se pulsa
            // «Sí» y la espera sigue; la sesión todavía no está activa.
            if (await TryAcceptKeepSignedInAsync().ConfigureAwait(false))
            {
                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
                continue;
            }

            OutlookBrowserGate gate = await InspectAsync(cancellationToken).ConfigureAwait(false);

            if (gate == OutlookBrowserGate.SessionActive)
            {
                return true;
            }

            consecutiveLogin = gate == OutlookBrowserGate.LoginRequired ? consecutiveLogin + 1 : 0;

            if (consecutiveLogin >= 2)
            {
                return false;
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        try
        {
            await ClosePreviousContextAsync().ConfigureAwait(false);
        }
        finally
        {
            _playwright?.Dispose();
            _context = null;
            _page = null;
            _playwright = null;
        }
    }

    /// <summary>
    /// S172: cierra el contexto abierto de este navegador, si lo hay, con su cierre normal y sin lanzar por
    /// un fallo —la ventana pudo cerrarse o morir a la mitad—: la re-apertura y la destrucción continúan
    /// igual. Deja el estado sin página ni contexto antes de cerrar, para que el limpiador de huérfanas
    /// (que corre después, dentro de <see cref="OpenAsync"/>) sepa que esta instancia ya no tiene ventana
    /// viva y no confunda sus propios procesos con una ventana ajena.
    /// </summary>
    private async Task ClosePreviousContextAsync()
    {
        IBrowserContext? previous = _context;
        _page = null;
        _context = null;

        if (previous is null)
        {
            return;
        }

        try
        {
            await previous.CloseAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            // El analista pudo cerrar la ventana de Edge a mano: no hay nada que cerrar y la corrida sigue.
        }
    }

    /// <summary>§2.30 r1-r2 y S102: Edge instalado, mismo perfil persistente; en headless sin ventana.</summary>
    private static BrowserTypeLaunchPersistentContextOptions LaunchOptions(bool headless) => new()
    {
        Channel = EdgeChannel,
        Headless = headless,
        ViewportSize = headless ? new ViewportSize { Width = 1366, Height = 900 } : ViewportSize.NoViewport,
        Args = headless
            ? ["--disable-background-timer-throttling", "--disable-renderer-backgrounding", "--disable-backgrounding-occluded-windows"]
            : ["--start-maximized"],
    };

    private IPage RequirePage() =>
        _page ?? throw new InvalidOperationException("El navegador de Outlook no está abierto.");

    /// <summary>S168: cierra las ventanas huérfanas del perfil propio antes de lanzar; jamás el Edge personal.</summary>
    private void CloseOrphanEdgeWindows() => _orphanWindows.CloseOrphanWindows(_profileDirectory, _context is not null);

    /// <summary>Espera a que la ventana muestre un estado reconocible o a que venza el plazo del paso.</summary>
    private async Task<OutlookBrowserGate> WaitForGateAsync(CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(StepTimeout);
        OutlookBrowserGate gate = OutlookBrowserGate.Unknown;
        bool sawLogin = false;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // §2.30 r4 (S74): la página «¿Mantener la sesión iniciada?» puede salir después de la contraseña o
            // de la verificación; se pulsa «Sí» y se sigue esperando el estado reconocible.
            if (await TryAcceptKeepSignedInAsync().ConfigureAwait(false))
            {
                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
                continue;
            }

            gate = await InspectAsync(cancellationToken).ConfigureAwait(false);

            if (gate is OutlookBrowserGate.SessionActive or OutlookBrowserGate.TwoFactorRequired)
            {
                return gate;
            }

            // El ingreso puede verse un instante antes de que Outlook muestre el error: se le da una vuelta más.
            sawLogin |= gate == OutlookBrowserGate.LoginRequired;

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        return sawLogin ? OutlookBrowserGate.LoginRequired : gate;
    }

    /// <summary>Espera a que uno de los campos esté visible en la ventana; falso si venció el plazo del paso.</summary>
    private async Task<bool> WaitForAnyVisibleAsync(string[] selectors, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(StepTimeout);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await AnyVisibleAsync(selectors).ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }
}
