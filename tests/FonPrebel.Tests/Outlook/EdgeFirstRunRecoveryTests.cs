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
    private sealed class ScriptedOpenBrowser : IOutlookBrowser, IOutlookManualSignInMonitor, IOutlookSessionAccountIdentityReader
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

        /// <summary>S180: cambia la pantalla entre sondeos, como la dejaría la persona al entrar.</summary>
        public Action? OnInspect
        {
            get => _inner.OnInspect;
            set => _inner.OnInspect = value;
        }

        /// <summary>S180: la identidad que el elemento dedicado de la página muestra; nula es «no se pudo leer».</summary>
        public string? SignedInAccount
        {
            get => _inner.SignedInAccount;
            set => _inner.SignedInAccount = value;
        }

        /// <summary>S180: la identidad que devuelve la lectura del menú de la cuenta (la que decide la aceptación).</summary>
        public string? MenuIdentity
        {
            get => _inner.MenuIdentity;
            set => _inner.MenuIdentity = value;
        }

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

        public Task<bool> IsWindowOpenAsync(CancellationToken cancellationToken = default) =>
            _inner.IsWindowOpenAsync(cancellationToken);

        public Task<string?> ReadSignedInAccountIdentityAsync(CancellationToken cancellationToken = default) =>
            _inner.ReadSignedInAccountIdentityAsync(cancellationToken);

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

    /// <summary>La apertura headless muere al instante; la visible vive y el camino manual sigue.</summary>
    private static ScriptedOpenBrowser HeadlessDiesBrowser(string account)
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

        // Tras la reapertura visible, la persona deja la sesión con la cuenta configurada en la ventana.
        browser.OnInspect = () =>
        {
            if (browser.Modes.Count >= 2)
            {
                browser.Gate = OutlookBrowserGate.SessionActive;
                browser.SignedInAccount = account;
                browser.MenuIdentity = account;
            }
        };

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
    /// Edge visible una vez, cierra su pantalla de bienvenida si aparece y el camino manual sigue hasta
    /// que la persona deja la sesión con la cuenta configurada.
    /// </summary>
    [Fact]
    public async Task S169_el_arranque_headless_que_muere_reintenta_una_vez_visible_y_el_flujo_continua()
    {
        ScriptedOpenBrowser browser = HeadlessDiesBrowser(Account);

        OutlookSessionResult result = await RunAsync(Context, browser);

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal([true, false], browser.Modes);
        Assert.Equal(1, browser.OpenedVisibleCount);
        Assert.Equal(0, browser.SignInCalls);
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
    /// El orden correcto al renovar: primero el navegador vivo, después el camino de sesión. Si Edge nunca
    /// llegó a abrirse, nada más se intenta y el motivo que se informa es el del arranque.
    /// </summary>
    [Fact]
    public async Task S169_con_el_navegador_muerto_no_se_intenta_nada_mas_y_el_motivo_es_el_del_arranque()
    {
        ScriptedOpenBrowser browser = AlwaysDiesBrowser();

        await Context.SetEmailAsync(Account, Secret);
        OutlookSessionService service = Context.ServiceFor(browser);

        OutlookSessionResult result = await service
            .EnsureSessionAsync(CancellationToken.None, OutlookSessionMode.Renew)
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(OutlookSessionFailureReason.ProfileUnopenable, result.Message);
        // Dos aperturas: la headless y su único reintento visible del primer arranque. Nunca un bucle.
        Assert.Equal([true, false], browser.Modes);
        Assert.Equal(0, browser.DiscardCalls);
        Assert.Equal(0, browser.SignInCalls);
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
        // La llamada vive en el final de OpenAsync y el cierre en su parcial (Welcome.cs), donde también
        // vive el reconocimiento y cierre de la bienvenida de Edge tras el descarte (S174).
        string browser = ReadSource("src/Fonprebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs");
        string welcome = ReadSource("src/Fonprebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.Welcome.cs");

        Assert.Contains("OpenTailAsync", browser, StringComparison.Ordinal);
        Assert.Contains("await TryDismissWelcomeScreenAsync(cancellationToken)", welcome, StringComparison.Ordinal);
        Assert.Contains("Not now", welcome, StringComparison.Ordinal);
        Assert.Contains("No ahora", welcome, StringComparison.Ordinal);
        Assert.Contains("Omitir", welcome, StringComparison.Ordinal);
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
