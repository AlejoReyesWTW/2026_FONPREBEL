using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Tests.Outlook;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S169 (T116, spec 0.63): cuando el primer arranque headless de Edge muere al instante —el perfil
/// propio todavía no estaba inicializado y Edge abandonó al no poder mostrar su importación de
/// bienvenida (exitCode 21)—, el motor de sesión reintenta <b>una sola vez</b> con ventana visible,
/// avisa al analista sin pedirle ninguna acción, cierra él mismo la pantalla de bienvenida si aparece
/// y continúa el flujo de siempre; el fallo que se informa es el del arranque, no el del descarte de
/// la sesión, y un segundo fallo no se reintenta en bucle.
/// </summary>
public sealed class EdgeFirstRunRecoveryTests : IDisposable
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

    private readonly OutlookTestContext _context = new();

    private OutlookTestContext Context => _context;
    public void Dispose() => _context.Dispose();

    /// <summary>Doble de navegador con fallo de apertura programable por modo.</summary>
    private sealed class ScriptedOpenBrowser : IOutlookBrowser
    {
        private readonly FakeOutlookBrowser _inner = new();

        /// <summary>Excepción que lanza una apertura; nulo deja pasar y delega en el doble interior.</summary>
        public Func<bool, Exception?>? OpenFailure { get; set; }

        /// <summary>Modo pedido en cada apertura, en orden, también cuando la apertura muere.</summary>
        public List<bool> Modes { get; } = [];

        public int OpenedVisibleCount => _inner.OpenedVisibleCount;

        public int OpenedHeadlessCount => _inner.OpenedHeadlessCount;

        public int SignInCalls => _inner.SignInCalls;

        public int DiscardCalls => _inner.DiscardCalls;

        public OutlookBrowserGate Gate
        {
            get => _inner.Gate;
            set => _inner.Gate = value;
        }

        public void EnqueueSignIn(params OutlookSignInOutcome[] outcomes) => _inner.EnqueueSignIn(outcomes);

        public Task OpenAsync(CancellationToken cancellationToken = default, bool headless = false)
        {
            Modes.Add(headless);

            if (OpenFailure?.Invoke(headless) is Exception failure)
            {
                throw failure;
            }

            return _inner.OpenAsync(cancellationToken, headless);
        }

        public Task<OutlookBrowserGate> InspectAsync(CancellationToken cancellationToken = default) =>
            _inner.InspectAsync(cancellationToken);

        public Task<string?> GetSignedInAccountAsync(CancellationToken cancellationToken = default) =>
            _inner.GetSignedInAccountAsync(cancellationToken);

        public Task DiscardSessionAsync(CancellationToken cancellationToken = default) =>
            _inner.DiscardSessionAsync(cancellationToken);

        public Task<OutlookSignInOutcome> SignInAsync(
            string account,
            string password,
            CancellationToken cancellationToken = default) =>
            _inner.SignInAsync(account, password, cancellationToken);

        public Task<bool> WaitForSessionAsync(CancellationToken cancellationToken = default) =>
            _inner.WaitForSessionAsync(cancellationToken);

        public Task<OutlookSendResult> SendEmailAsync(
            OutlookEmailMessage message,
            CancellationToken cancellationToken = default) =>
            _inner.SendEmailAsync(message, cancellationToken);

        public ValueTask DisposeAsync() => _inner.DisposeAsync();
    }

    /// <summary>La apertura headless muere al instante; la visible vive y el flujo sigue.</summary>
    private static ScriptedOpenBrowser HeadlessDiesBrowser()
    {
        ScriptedOpenBrowser browser = new()
        {
            Gate = OutlookBrowserGate.LoginRequired,
            OpenFailure = headless => headless
                ? new OutlookEdgeLaunchFailure(
                    OutlookSessionFailureReason.ProfileUnopenable,
                    new PlaywrightException("Target page, context or browser has been closed"))
                : null,
        };
        browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        return browser;
    }

    /// <summary>Toda apertura muere, headless o visible: el reintento también falla.</summary>
    private static ScriptedOpenBrowser AlwaysDiesBrowser() => new()
    {
        OpenFailure = _ => new OutlookEdgeLaunchFailure(
            OutlookSessionFailureReason.ProfileUnopenable,
            new PlaywrightException("Target page, context or browser has been closed")),
    };

    private async Task<OutlookSessionResult> RunAsync(OutlookTestContext context, IOutlookBrowser browser)
    {
        await context.SetEmailAsync(Account, Secret);
        OutlookSessionService service = context.ServiceFor(browser);

        return await service.EnsureSessionAsync(CancellationToken.None, OutlookSessionMode.Send);
    }

    /// <summary>
    /// El camino del analista: la primera apertura headless muere al instante, el motor avisa, abre
    /// Edge visible una vez, ingresa en headless con las credenciales y la sesión queda activa.
    /// </summary>
    [Fact]
    public async Task S169_el_arranque_headless_que_muere_reintenta_una_vez_visible_y_el_flujo_continua()
    {
        ScriptedOpenBrowser browser = HeadlessDiesBrowser();

        OutlookSessionResult result = await RunAsync(Context, browser);

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal([true, false], browser.Modes);
        Assert.Equal(1, browser.OpenedVisibleCount);
        Assert.Equal(1, browser.SignInCalls);
        // El aviso informa lo que la app hizo, sin pedirle acción alguna al analista.
        Assert.Contains(OutlookSessionService.WelcomeWindowNotice, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("pulsa", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cierre", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Máximo un reintento por operación: si el arranque visible también muere, el resultado falla con
    /// el motivo del arranque (nunca «no se pudo descartar la sesión…») y no se vuelve a intentar.
    /// </summary>
    [Fact]
    public async Task S169_si_el_arranque_visible_tambien_muere_el_motivo_es_el_del_arranque_y_no_se_reintenta_en_bucle()
    {
        ScriptedOpenBrowser browser = AlwaysDiesBrowser();

        OutlookSessionResult result = await RunAsync(Context, browser);

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(OutlookSessionFailureReason.ProfileUnopenable, result.Message);
        // Dos aperturas: la headless y su único reintento visible. Nunca un bucle.
        Assert.Equal([true, false], browser.Modes);
        Assert.Equal(0, browser.DiscardCalls);
        Assert.Equal(0, browser.SignInCalls);
    }

    /// <summary>
    /// El orden correcto al renovar: primero el navegador vivo, después el descarte. Si Edge nunca
    /// llegó a abrirse, el descarte no se intenta y el motivo que se informa es el del arranque.
    /// </summary>
    [Fact]
    public async Task S169_con_el_navegador_muerto_el_descarte_no_se_intenta_y_el_motivo_es_el_del_arranque()
    {
        ScriptedOpenBrowser browser = AlwaysDiesBrowser();

        await Context.SetEmailAsync(Account, Secret);
        OutlookSessionService service = Context.ServiceFor(browser);

        OutlookSessionResult result = await service
            .EnsureSessionAsync(CancellationToken.None, OutlookSessionMode.Renew)
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(OutlookSessionFailureReason.ProfileUnopenable, result.Message);
        Assert.NotEqual(OutlookSessionService.SessionDiscardFailedMessage, result.Message);
        Assert.Equal(0, browser.DiscardCalls);
    }

    /// <summary>
    /// Con el perfil ya inicializado el camino headless de siempre no cambia: un arranque headless
    /// que muere por otra causa (por ejemplo el perfil ocupado) no dispara el reintento visible,
    /// porque esa regla es sólo para el primer arranque de un perfil sin inicializar.
    /// </summary>
    [Fact]
    public async Task S169_sin_perfil_nuevo_no_hay_reintento_visible()
    {
        await Context.WriteInitializedMarkAsync();
        ScriptedOpenBrowser browser = AlwaysDiesBrowser();

        OutlookSessionResult result = await RunAsync(Context, browser);

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Single(browser.Modes);
        Assert.Equal(0, browser.OpenedVisibleCount);
    }

    /// <summary>El aviso de la ventana de bienvenida es fijo, corto y sin acciones manuales.</summary>
    [Fact]
    public void S169_el_aviso_de_la_pantalla_de_bienvenida_no_pide_acciones_manuales()
    {
        string notice = OutlookSessionService.WelcomeWindowNotice;

        Assert.Equal(
            "Edge se abrió con su pantalla de bienvenida y la aplicación la cerró sola; continúa el ingreso con el correo configurado.",
            notice);
        Assert.DoesNotContain("\\", notice, StringComparison.Ordinal);
        Assert.DoesNotContain("@", notice, StringComparison.Ordinal);
    }

    /// <summary>
    /// El cierre automático de la bienvenida vive en la apertura visible del navegador: busca el botón
    /// de «No ahora»/«Not now»/«Skip»/«Omitir»/«Más tarde» y lo pulsa; la regla está declarada en el
    /// mismo archivo que abre Edge.
    /// </summary>
    [Fact]
    public void S169_el_navegador_declara_el_cierre_automatico_de_la_pantalla_de_bienvenida()
    {
        // La llamada vive en OpenAsync (PlaywrightOutlookBrowser.cs) y el cierre en su parcial (Welcome.cs).
        string browser = ReadSource("src/Fonprebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs");
        string welcome = ReadSource("src/Fonprebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.Welcome.cs");

        Assert.Contains("TryDismissWelcomeScreenAsync", browser, StringComparison.Ordinal);
        Assert.Contains("TryDismissWelcomeScreenAsync", welcome, StringComparison.Ordinal);
        Assert.Contains("Not now", welcome, StringComparison.Ordinal);
        Assert.Contains("No ahora", welcome, StringComparison.Ordinal);
        Assert.Contains("Omitir", welcome, StringComparison.Ordinal);
        // El botón se busca en la apertura visible: la pantalla de bienvenida de Edge no aparece en headless.
        Assert.Contains(
            "await TryDismissWelcomeScreenAsync(cancellationToken)",
            browser,
            StringComparison.Ordinal);
    }

    private static string ReadSource(string relativePath)
    {
        string root = FindRoot(AppContext.BaseDirectory);

        return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
    }

    private static string FindRoot(string start)
    {
        DirectoryInfo? current = new(start);

        while (current is not null && !File.Exists(Path.Combine(current.FullName, "FonPrebel.sln")))
        {
            current = current.Parent;
        }

        return current?.FullName ?? start;
    }
}
