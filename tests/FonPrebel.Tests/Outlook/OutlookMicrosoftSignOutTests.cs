using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S177 (spec 0.70, §2.30 r52): tras el descarte, si el buzón vuelve a abrirse solo —la cuenta de Windows
/// del equipo firma a Microsoft a callada (SSO/WAM) y lo hace incluso con el perfil recién borrado— el motor
/// <b>no se rinde</b>: cierra la sesión de Microsoft desde el navegador (una sola vez por operación), vuelve
/// a navegar a Outlook y mira la pantalla; con la «Selección de la cuenta» o el ingreso a la vista sigue el
/// ingreso con la cuenta configurada, y si aun así la sesión vuelve a aparecer se detiene con el diagnóstico
/// honesto. El cierre usa el extremo de cierre de sesión de Microsoft 365 sin <c>post_logout_redirect_uri</c>.
/// </summary>
public sealed class OutlookMicrosoftSignOutTests : IDisposable
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

    private readonly TempDirectory _files = new();

    public void Dispose() => _files.Dispose();

    // ------------------------------------------------------------------
    // El camino del motor de sesión, con el doble del navegador.
    // ------------------------------------------------------------------

    /// <summary>
    /// S177: tras el descarte la pantalla vuelve a ser sesión activa ⇒ se intenta cerrar la sesión de
    /// Microsoft (una sola vez) y se vuelve a navegar a Outlook; con la pantalla de ingreso de vuelta, el
    /// ingreso sigue con la cuenta configurada y la sesión queda activa. RED: hoy el motor se rinde sin
    /// intentarlo («el descarte no dejó una pantalla de ingreso; el envío de correos se detiene.»).
    /// </summary>
    [Fact]
    public async Task S177_tras_el_descarte_con_sesion_activa_se_cierra_la_sesion_de_microsoft_una_sola_vez_y_llega_al_login()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.OnDiscard = () => context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.OnSignOut = () => context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.SignOutGate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(1, context.Browser.SignOutCalls);
        Assert.Equal(1, context.Browser.SignInCalls);
        Assert.Equal(Account, context.Browser.ReceivedAccount);
        Assert.Equal(EmailSessionState.ACTIVA, (await context.ReadEmailAsync()).SessionState);
        Assert.Contains(
            OutlookSessionService.MicrosoftSignOutNotice,
            string.Join('\n', context.ExecutionLogLines()),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// S177: con la «Selección de la cuenta» de vuelta tras el cierre, el motor pulsa «Usar otra cuenta» por
    /// el camino de siempre (§2.30 r16) y llega al login, donde escribe la cuenta configurada.
    /// </summary>
    [Fact]
    public async Task S177_con_la_seleccion_de_cuenta_tras_el_cierre_llega_al_login_con_la_cuenta_configurada()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.OnDiscard = () => context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.OnSignOut = () => context.Browser.Gate = OutlookBrowserGate.LoginRequired;
        context.Browser.SignOutGate = OutlookBrowserGate.LoginRequired;
        context.Browser.EnqueueSignIn(OutlookSignInOutcome.SignedIn);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Active, result.Outcome);
        Assert.Equal(1, context.Browser.SignOutCalls);
        Assert.Equal(1, context.Browser.SignInCalls);
        Assert.Equal(Account, context.Browser.ReceivedAccount);
    }

    /// <summary>
    /// S177: si después de cerrar la sesión de Microsoft la sesión vuelve a aparecer —la sesión de Windows no
    /// se rompió—, no hay reintento en bucle: un solo intento, sin ingreso, y el motivo final es el honesto
    /// (la sesión la abre la cuenta de Windows del equipo), con el diagnóstico «Se vio: …» sin correos ni rutas.
    /// </summary>
    [Fact]
    public async Task S177_si_despues_del_cierre_sigue_la_sesion_activa_para_y_lo_dice_con_el_diagnostico_honesto()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.OnDiscard = () => context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.SignOutGate = OutlookBrowserGate.SessionActive;
        context.Browser.LastScreen = OutlookScreenSnapshot.Create(
            OutlookBrowserGate.SessionActive,
            "Bandeja de seguros.fonprebel@ejemplo.test",
            "https://outlook.cloud.microsoft/mail/?auth=2",
            []);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(1, context.Browser.SignOutCalls);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(EmailSessionState.CADUCADA, (await context.ReadEmailAsync()).SessionState);

        Assert.Contains(
            "La sesión de Outlook la abre la cuenta de Windows de este equipo (SSO)",
            result.Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "hay que cerrar esa sesión en Outlook o usar una cuenta de Windows que no la tenga",
            result.Message,
            StringComparison.Ordinal);
        Assert.Contains("Se vio:", result.Message, StringComparison.Ordinal);
        Assert.Contains("sitio outlook.cloud.microsoft", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Account, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("auth=2", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\\", result.Message, StringComparison.Ordinal);

        string log = string.Join('\n', context.ExecutionLogLines());
        Assert.Contains("cuenta de Windows de este equipo", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Account, log, StringComparison.Ordinal);
    }

    /// <summary>
    /// S177: si el cierre de sesión de Microsoft no se pudo hacer —por ejemplo un fallo de red al llegar al
    /// extremo de cierre—, no se esconde: el motivo lo dice y conserva el diagnóstico de lo que se vio.
    /// </summary>
    [Fact]
    public async Task S177_si_el_cierre_no_se_pudo_hacer_el_motivo_lo_dice_y_conserva_lo_que_se_vio()
    {
        using OutlookTestContext context = new();
        await context.SetEmailAsync(Account, Secret);
        context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.OnDiscard = () => context.Browser.Gate = OutlookBrowserGate.SessionActive;
        context.Browser.SignOutGate = null;
        context.Browser.LastScreen = OutlookScreenSnapshot.Create(
            OutlookBrowserGate.SessionActive,
            "Bandeja de seguros.fonprebel@ejemplo.test",
            "https://outlook.cloud.microsoft/mail/?auth=2",
            []);

        OutlookSessionResult result = await context.Service.EnsureSessionAsync();

        Assert.Equal(OutlookSessionOutcome.Failed, result.Outcome);
        Assert.Equal(1, context.Browser.SignOutCalls);
        Assert.Equal(0, context.Browser.SignInCalls);
        Assert.Equal(EmailSessionState.CADUCADA, (await context.ReadEmailAsync()).SessionState);
        Assert.Contains(
            OutlookSessionService.MicrosoftSignOutFailedMessage,
            result.Message,
            StringComparison.Ordinal);
        Assert.Contains("Se vio:", result.Message, StringComparison.Ordinal);
        Assert.Contains("sitio outlook.cloud.microsoft", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Account, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\\", result.Message, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------
    // El navegador real (la página de mentira de Playwright).
    // ------------------------------------------------------------------

    private PlaywrightOutlookBrowser NewBrowser(FakeOutlookPageState state, TimeSpan? hostSettle = null)
    {
        IPage page = FakePlaywrightPage.Create(state);

        return new PlaywrightOutlookBrowser(
            Path.Combine(_files.Path, "perfil"),
            page,
            stepTimeout: TimeSpan.FromMilliseconds(150),
            pollInterval: TimeSpan.FromMilliseconds(1),
            hostSettle: hostSettle ?? TimeSpan.FromMilliseconds(60));
    }

    /// <summary>
    /// S177: el cierre navega al extremo de cierre de sesión de Microsoft 365 (sin post_logout_redirect_uri),
    /// espera a que termine y vuelve a navegar a Outlook web; el estado que devuelve es el de la pantalla.
    /// </summary>
    [Fact]
    public async Task S177_el_cierre_de_sesion_navega_al_extremo_de_logout_y_vuelve_a_outlook()
    {
        FakeOutlookPageState state = new()
        {
            Url = "https://outlook.cloud.microsoft/mail/",
            Title = "Outlook",
        };
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.MicrosoftLogoutUrl)
            {
                state.Url = "https://login.microsoftonline.com/common/oauth2/v2.0/logout";
            }
            else if (url == PlaywrightOutlookBrowser.OutlookMailUrl)
            {
                state.Url = "https://login.microsoftonline.com/common/login";
                state.VisibleSelectors.Add("#i0116");
            }
        };
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        OutlookBrowserGate? gate = await browser.SignOutMicrosoftAsync();

        Assert.Equal(OutlookBrowserGate.LoginRequired, gate);
        Assert.Contains("goto:" + PlaywrightOutlookBrowser.MicrosoftLogoutUrl, state.Actions);
        Assert.Contains("goto:" + PlaywrightOutlookBrowser.OutlookMailUrl, state.Actions);
        Assert.NotEqual(
            state.Actions.IndexOf("goto:" + PlaywrightOutlookBrowser.MicrosoftLogoutUrl),
            state.Actions.IndexOf("goto:" + PlaywrightOutlookBrowser.OutlookMailUrl));
    }

    /// <summary>
    /// S177: si la sesión de Windows volvió a abrir el buzón a pesar del cierre —la dirección se queda en el
    /// host de Outlook, cargada y estable—, el estado que devuelve el cierre es sesión activa: es el caso
    /// honesto que el motor reporta tal cual, sin vueltas infinitas.
    /// </summary>
    [Fact]
    public async Task S177_si_la_sesion_de_windows_volvio_a_abrir_el_buzon_el_cierre_reporta_sesion_activa()
    {
        FakeOutlookPageState state = new()
        {
            Url = "https://outlook.cloud.microsoft/mail/",
            Title = "Email - usuario - Outlook",
        };
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.MicrosoftLogoutUrl)
            {
                state.Url = "https://login.microsoftonline.com/common/oauth2/v2.0/logout";
            }
            else if (url == PlaywrightOutlookBrowser.OutlookMailUrl)
            {
                state.Url = "https://outlook.cloud.microsoft/mail/";
            }
        };
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        OutlookBrowserGate? gate = await browser.SignOutMicrosoftAsync();

        Assert.Equal(OutlookBrowserGate.SessionActive, gate);
    }

    /// <summary>
    /// S177: si el extremo de cierre de sesión no se puede alcanzar —por ejemplo un fallo de red—, el cierre
    /// no se inventa: devuelve nulo y el motivo del motor lo dice en vez de esconderlo.
    /// </summary>
    [Fact]
    public async Task S177_si_no_se_llega_al_extremo_de_logout_el_cierre_falla_sin_inventar()
    {
        FakeOutlookPageState state = new()
        {
            Url = "https://outlook.cloud.microsoft/mail/",
            Title = "Outlook",
        };
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.MicrosoftLogoutUrl)
            {
                throw new TimeoutException("la red no llega al extremo de cierre");
            }
        };
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        OutlookBrowserGate? gate = await browser.SignOutMicrosoftAsync();

        Assert.Null(gate);
        Assert.Contains("goto:" + PlaywrightOutlookBrowser.MicrosoftLogoutUrl, state.Actions);
        Assert.DoesNotContain("goto:" + PlaywrightOutlookBrowser.OutlookMailUrl, state.Actions);
    }

    /// <summary>
    /// S177: con la «Selección de la cuenta» a la vista después del cierre, el camino de siempre (§2.30 r16)
    /// pulsa «Usar otra cuenta» y llega al login, donde escribe la cuenta configurada y su contraseña.
    /// </summary>
    [Fact]
    public async Task S177_tras_el_cierre_la_seleccion_de_cuenta_pulsa_usar_otra_cuenta_y_llega_al_login()
    {
        FakeOutlookPageState state = new()
        {
            Url = "https://login.microsoftonline.com/common/login",
            Title = "Seleccionar cuenta",
        };
        state.VisibleSelectors.Add("#tilesHolder");
        state.VisibleSelectors.Add("#otherTile");
        state.VisibleSelectors.Add("#idSIButton9");
        state.OnClick = selector =>
        {
            if (selector == "#otherTile")
            {
                state.VisibleSelectors.Add("#i0116");
            }
        };
        state.OnFill = (selector, _) =>
        {
            if (selector == "#i0116")
            {
                state.VisibleSelectors.Add("#i0118");
            }
        };
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        await browser.SignInAsync(Account, Secret);

        Assert.Contains("click:#otherTile", state.Actions);
        Assert.Contains("fill:#i0116", state.Actions);
        Assert.Contains("fill:#i0118", state.Actions);
        Assert.Equal(Account, state.FilledValues[0]);
        Assert.Equal(2, state.FilledValues.Count);
    }
}
