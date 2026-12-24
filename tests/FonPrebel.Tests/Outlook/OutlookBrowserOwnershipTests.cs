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
    private sealed class OwnershipBrowser : IOutlookBrowser
    {
        private readonly FakeOutlookBrowser _inner = new();

        /// <summary>Falla a pedido al abrir Edge, como el lanzamiento real.</summary>
        public Func<bool, Exception?>? OpenFailure { get; set; }

        public OutlookBrowserGate Gate
        {
            get => _inner.Gate;
            set => _inner.Gate = value;
        }

        /// <summary>La marca de «destruido» que ve cada inspección, en orden.</summary>
        public List<bool> DisposedAtInspection { get; } = [];

        /// <summary>Modo pedido en cada apertura, en orden.</summary>
        public List<bool> Modes { get; } = [];

        public bool Disposed => _inner.Disposed;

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

        public ValueTask DisposeAsync() => _inner.DisposeAsync();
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
        browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        OutlookSessionResult result = await _context.ServiceFor(browser)
            .EnsureSessionAsync(CancellationToken.None, OutlookSessionMode.Send);

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.NotEmpty(browser.DisposedAtInspection);
        Assert.All(browser.DisposedAtInspection, disposed => Assert.False(disposed));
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
        browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        OutlookSessionResult result = await _context.ServiceFor(browser)
            .EnsureSessionAsync(CancellationToken.None, OutlookSessionMode.Send);

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.DoesNotContain(
            "El navegador de Outlook no está abierto.",
            result.Message,
            StringComparison.Ordinal);
        Assert.All(browser.DisposedAtInspection, disposed => Assert.False(disposed));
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
}
