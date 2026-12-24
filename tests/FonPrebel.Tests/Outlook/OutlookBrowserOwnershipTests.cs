using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Tests.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S170 (T117, spec 0.64): la propiedad del navegador de Outlook. El navegador lo usa y lo destruye
/// <b>quien lo recibe</b> —el flujo de la sesión lo declara con su propio <c>await using</c> al
/// recibirlo—; el método que lo abre <b>no lo destruye al devolverlo</b>. El <c>await using</c> en la
/// apertura (defecto visto en producción el 23/12/2026) cerraba Edge antes de entregarlo y quien lo
/// recibía llegaba un navegador ya cerrado: la comprobación fallaba con «El navegador de Outlook no
/// está abierto.» sin que Edge se abriera a la vista (se abría headless y moría al instante). Si la
/// apertura falla, el navegador se destruye antes de propagar el fallo, para no dejar una ventana de
/// Edge huérfana.
///
/// S171 (T118, spec 0.65): el blindaje de ese contrato. La destrucción queda garantizada en **toda**
/// salida en la que el navegador todavía no tiene dueño —también si un suscriptor de la fase
/// «Comprobando» lanza una excepción antes del primer intento de apertura—; cuando la apertura falla,
/// el **motivo real del arranque siempre gana** (un fallo al destruir el navegador no reemplaza la
/// excepción original) y una fábrica que no entrega navegador no rompe la salida; la vía de
/// recuperación del primer arranque entrega el navegador **vivo** a quien lo recibe, igual que la
/// apertura directa; y las pruebas de éxito comprueban el contrato completo: llega vivo a quien lo
/// usa y, al terminar la operación, **quedó destruido por quien lo recibió**.
/// </summary>
public sealed class OutlookBrowserOwnershipTests : IDisposable
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

    private readonly OutlookTestContext _context = new();

    public void Dispose() => _context.Dispose();

    /// <summary>
    /// Doble que anota la marca de «destruido» en el momento exacto en que el flujo lo recibe y lo
    /// inspecciona: con el defecto del <c>await using</c> la apertura destruía el navegador al salir
    /// del método, así que la inspección lo veía ya cerrado.
    /// </summary>
    private sealed class OwnershipBrowser : IOutlookBrowser, IOutlookManualSignInMonitor, IOutlookSessionAccountIdentityReader
    {
        private readonly FakeOutlookBrowser _inner = new();

        /// <summary>Falla a pedido al abrir Edge, como el lanzamiento real.</summary>
        public Func<bool, Exception?>? OpenFailure { get; set; }

        /// <summary>
        /// Falla a pedido al destruir el navegador (S171): el motivo real del arranque no lo puede pisar.
        /// </summary>
        public Func<Exception?>? DisposeFailure { get; set; }

        public OutlookBrowserGate Gate
        {
            get => _inner.Gate;
            set => _inner.Gate = value;
        }

        /// <summary>S180: la identidad que el elemento dedicado del menú de la cuenta muestra; nula es «no se pudo leer».</summary>
        public string? MenuIdentity
        {
            get => _inner.MenuIdentity;
            set => _inner.MenuIdentity = value;
        }

        /// <summary>La marca de «destruido» que ve cada inspección, en orden.</summary>
        public List<bool> DisposedAtInspection { get; } = [];

        /// <summary>Modo pedido en cada apertura, en orden.</summary>
        public List<bool> Modes { get; } = [];

        public bool Disposed => _inner.Disposed;

        /// <summary>S180: cambia la pantalla entre sondeos, como la dejaría la persona al entrar.</summary>
        public Action? OnInspect
        {
            get => _inner.OnInspect;
            set => _inner.OnInspect = value;
        }

        public Task<bool> IsWindowOpenAsync(CancellationToken cancellationToken = default) =>
            _inner.IsWindowOpenAsync(cancellationToken);

        public Task<string?> ReadSignedInAccountIdentityAsync(CancellationToken cancellationToken = default) =>
            _inner.ReadSignedInAccountIdentityAsync(cancellationToken);

        public Task OpenAsync(CancellationToken cancellationToken = default, bool headless = false)
        {
            Modes.Add(headless);

            if (OpenFailure?.Invoke(headless) is Exception failure)
            {
                throw failure;
            }

            return _inner.OpenAsync(cancellationToken, headless);
        }

        public Task<OutlookBrowserGate> InspectAsync(CancellationToken cancellationToken = default)
        {
            DisposedAtInspection.Add(_inner.Disposed);

            return _inner.InspectAsync(cancellationToken);
        }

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

        public ValueTask DisposeAsync()
        {
            if (DisposeFailure?.Invoke() is Exception failure)
            {
                throw failure;
            }

            return _inner.DisposeAsync();
        }
    }

    /// <summary>
    /// El navegador que la apertura entrega llega <b>vivo</b> a quien lo usa: la marca de «destruido»
    /// sigue en falso en el momento de la inspección; lo destruye quien lo recibe, no quien lo abre.
    /// </summary>
    [Fact]
    public async Task S170_el_navegador_devuelto_por_la_apertura_llega_vivo_a_quien_lo_usa()
    {
        await _context.SetEmailAsync(Account, Secret);
        OwnershipBrowser browser = new() { Gate = OutlookBrowserGate.LoginRequired };
        LetAnalystSignIn(browser);

        OutlookSessionResult result = await _context.ServiceFor(browser)
            .EnsureSessionAsync(CancellationToken.None, OutlookSessionMode.Send);

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.NotEmpty(browser.DisposedAtInspection);
        Assert.All(browser.DisposedAtInspection, disposed => Assert.False(disposed));
        // S171: el contrato completo —quien lo recibe lo destruye al terminar la operación.
        Assert.True(browser.Disposed);
    }

    /// <summary>
    /// S171 (R3-001): el aviso de la fase «Comprobando» se publica dentro del <c>try</c> cuyo
    /// <c>catch</c> destruye el navegador, así que si un suscriptor de fase lanza antes del primer
    /// intento de apertura, el navegador <b>queda destruido</b>: no hay ninguna salida con una ventana
    /// de Edge huérfana entre la creación y el primer intento.
    /// </summary>
    [Fact]
    public async Task S171_si_un_suscriptor_de_fase_lanza_el_navegador_queda_destruido()
    {
        await _context.SetEmailAsync(Account, Secret);
        OwnershipBrowser browser = new() { Gate = OutlookBrowserGate.LoginRequired };
        OutlookSessionService service = _context.ServiceFor(browser);
        bool alreadyThrew = false;
        service.StatusChanged += (_, _) =>
        {
            if (alreadyThrew)
            {
                return;
            }

            alreadyThrew = true;
            throw new InvalidOperationException("Suscriptor que lanza.");
        };

        OutlookSessionResult result = await service.EnsureSessionAsync(
            CancellationToken.None,
            OutlookSessionMode.Send);

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.True(browser.Disposed);
    }

    /// <summary>
    /// S171 (R3-002): si destruir el navegador falla, ese fallo <b>no</b> reemplaza la excepción
    /// original de la apertura: el motivo real del arranque —el «El perfil de Edge no se pudo
    /// abrir.» que la vía de reintento arma para contar por qué no arrancó— sigue llegando a la
    /// tarjeta. La excepción primaria siempre gana.
    /// </summary>
    [Fact]
    public async Task S171_si_destruir_el_navegador_falla_el_motivo_real_del_arranque_sigue_ganando()
    {
        await _context.SetEmailAsync(Account, Secret);
        // S169: el perfil ya funciona, así que el fallo del arranque no dispara el reintento visible.
        await _context.WriteInitializedMarkAsync();
        OwnershipBrowser browser = new()
        {
            OpenFailure = _ => new OutlookEdgeLaunchFailure(
                OutlookSessionFailureReason.ProfileUnopenable,
                new PlaywrightException("Target page, context or browser has been closed")),
            DisposeFailure = () => new InvalidOperationException("El navegador no se pudo cerrar."),
        };

        OutlookSessionResult result = await _context.ServiceFor(browser)
            .EnsureSessionAsync(CancellationToken.None, OutlookSessionMode.Send);

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(OutlookSessionFailureReason.ProfileUnopenable, result.Message);
    }

    /// <summary>
    /// S171 (R3-003): la vía de recuperación del primer arranque de S169 —el arranque headless muere
    /// al instante en un perfil sin inicializar y el reintento visible tiene éxito— entrega el
    /// navegador <b>vivo</b> a quien lo recibe, igual que la apertura directa: la marca de
    /// «destruido» sigue en falso en el momento de la inspección, y quien lo recibe lo destruye al
    /// terminar la operación.
    /// </summary>
    [Fact]
    public async Task S171_la_via_de_recuperacion_del_primer_arranque_entrega_el_navegador_vivo()
    {
        await _context.SetEmailAsync(Account, Secret);
        // Sin marca de perfil inicializado: el arranque headless muere y la app reabre visible una vez.
        bool headlessAlreadyFailed = false;
        OwnershipBrowser browser = new()
        {
            OpenFailure = headless =>
            {
                if (headless && !headlessAlreadyFailed)
                {
                    headlessAlreadyFailed = true;
                    return new PlaywrightException("Target page, context or browser has been closed");
                }

                return null;
            },
            Gate = OutlookBrowserGate.LoginRequired,
        };
        LetAnalystSignIn(browser);

        OutlookSessionResult result = await _context.ServiceFor(browser)
            .EnsureSessionAsync(CancellationToken.None, OutlookSessionMode.Send);

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal([true, false], browser.Modes);
        Assert.NotEmpty(browser.DisposedAtInspection);
        Assert.All(browser.DisposedAtInspection, disposed => Assert.False(disposed));
        // S171: el contrato completo —quien lo recibe lo destruye al terminar la operación.
        Assert.True(browser.Disposed);
    }

    /// <summary>
    /// El flujo completo comprobación → inspección → sesión llega a la sesión activa sin el mensaje
    /// «El navegador de Outlook no está abierto.», que era el síntoma visible del defecto.
    /// </summary>
    [Fact]
    public async Task S170_la_comprobacion_llega_a_la_sesion_activa_sin_decir_que_el_navegador_no_esta_abierto()
    {
        await _context.SetEmailAsync(Account, Secret);
        OwnershipBrowser browser = new() { Gate = OutlookBrowserGate.LoginRequired };
        LetAnalystSignIn(browser);

        OutlookSessionResult result = await _context.ServiceFor(browser)
            .EnsureSessionAsync(CancellationToken.None, OutlookSessionMode.Send);

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.DoesNotContain(
            "El navegador de Outlook no está abierto.",
            result.Message,
            StringComparison.Ordinal);
        Assert.All(browser.DisposedAtInspection, disposed => Assert.False(disposed));
        // S171: el contrato completo —quien lo recibe lo destruye al terminar la operación.
        Assert.True(browser.Disposed);
    }

    /// <summary>
    /// Si la apertura falla, el navegador <b>sí</b> se destruye antes de propagar el fallo: no queda
    /// una ventana de Edge huérfana usando el perfil propio.
    /// </summary>
    [Fact]
    public async Task S170_si_la_apertura_falla_el_navegador_se_destruye_para_no_dejar_un_edge_huerfano()
    {
        await _context.SetEmailAsync(Account, Secret);
        // S169: el perfil ya funciona, así que el fallo del arranque no dispara el reintento visible.
        await _context.WriteInitializedMarkAsync();
        OwnershipBrowser browser = new()
        {
            OpenFailure = _ => new OutlookEdgeLaunchFailure(
                OutlookSessionFailureReason.ProfileUnopenable,
                new PlaywrightException("Target page, context or browser has been closed")),
        };

        OutlookSessionResult result = await _context.ServiceFor(browser)
            .EnsureSessionAsync(CancellationToken.None, OutlookSessionMode.Send);

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(OutlookSessionFailureReason.ProfileUnopenable, result.Message);
        // La apertura headless falló y no hubo reintento visible: el navegador se destruyó al fallar.
        Assert.Single(browser.Modes);
        Assert.True(browser.Disposed);
    }

    /// <summary>S180: deja en el doble que la persona terminó de iniciar sesión en la ventana visible.</summary>
    private static void LetAnalystSignIn(OwnershipBrowser browser)
    {
        browser.Gate = OutlookBrowserGate.SessionActive;
        browser.MenuIdentity = Account;
    }
}
