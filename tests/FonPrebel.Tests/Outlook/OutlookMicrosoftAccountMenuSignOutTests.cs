using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S179 (T126, spec 0.72, §2.30 r54): el cierre de sesión se hace por el **menú de la cuenta de Outlook** —
/// el control «mectrl» de Microsoft, con el DOM real que dio el analista (Outlook web en inglés)—:
/// <c>#mectrl_main_toggle</c> (o el avatar <c>#mectrl_headerPicture</c> cuando falta el primero) abre el
/// menú, y dentro se pulsa la opción «Sign in with a different account» («Iniciar sesión con otra cuenta»,
/// la vía directa al ingreso para otra cuenta) o, si no está, el botón de cierre <c>#mectrl_body_signOut</c>
/// (<c>aria-label="Sign out of this account"</c>, texto «Sign out»/«Cerrar sesión»). Si el menú no aparece,
/// el respaldo es la vía de la URL de cierre de Microsoft con su botón (S177/S178). Nada de correos ni
/// rutas del usuario en la bitácora.
/// </summary>
public sealed class OutlookMicrosoftAccountMenuSignOutTests : IDisposable
{
    private const string OtherAccountOption = "text=\"Sign in with a different account\"";
    private const string OtherAccountOptionEs = "text=\"Iniciar sesión con otra cuenta\"";

    private readonly TempDirectory _files = new();
    private readonly OutlookTestContext _context = new();

    public void Dispose()
    {
        _context.Dispose();
        _files.Dispose();
    }

    private PlaywrightOutlookBrowser NewBrowser(FakeOutlookPageState state, Serilog.ILogger? logger = null)
    {
        IPage page = FakePlaywrightPage.Create(state);

        return new PlaywrightOutlookBrowser(
            Path.Combine(_files.Path, "perfil"),
            page,
            logger,
            stepTimeout: TimeSpan.FromMilliseconds(150),
            pollInterval: TimeSpan.FromMilliseconds(1),
            hostSettle: TimeSpan.FromMilliseconds(60));
    }

    private static FakeOutlookPageState NewState() => new()
    {
        Url = "https://outlook.cloud.microsoft/mail/",
        Title = "Outlook",
    };

    /// <summary>El menú de la cuenta abre al pulsar el disparador dado: aparecen sus opciones.</summary>
    private static void OpenMenuOnClick(FakeOutlookPageState state, string trigger, bool withOtherAccountOption)
    {
        state.OnClick = selector =>
        {
            if (selector == trigger)
            {
                state.VisibleSelectors.Add("#mectrl_body_signOut");

                if (withOtherAccountOption)
                {
                    state.VisibleSelectors.Add(OtherAccountOption);
                }
            }
        };
    }

    // ------------------------------------------------------------------
    // El menú de la cuenta es la vía del cierre (S179).
    // ------------------------------------------------------------------

    /// <summary>
    /// S179: el menú se abre con <c>#mectrl_main_toggle</c> y, dentro, se pulsa la opción «Sign in with a
    /// different account» —la vía directa al ingreso para otra cuenta—; el respaldo de la URL de cierre no
    /// se usa. RED: hoy el cierre navega directo a la URL de logout sin tocar el menú de la cuenta.
    /// </summary>
    [Fact]
    public async Task S179_el_menu_de_la_cuenta_se_abre_con_el_toggle_y_se_pulsa_la_opcion_de_otra_cuenta()
    {
        FakeOutlookPageState state = NewState();
        state.VisibleSelectors.Add("#mectrl_main_toggle");
        OpenMenuOnClick(state, "#mectrl_main_toggle", withOtherAccountOption: true);
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.OutlookMailUrl)
            {
                state.Url = "https://login.microsoftonline.com/common/login";
                state.VisibleSelectors.Add("#i0116");
            }
        };
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        OutlookBrowserGate? gate = await browser.SignOutMicrosoftAsync();

        Assert.Equal(OutlookBrowserGate.LoginRequired, gate);
        Assert.Contains("click:#mectrl_main_toggle", state.Actions);
        Assert.Contains("click:" + OtherAccountOption, state.Actions);
        Assert.Contains("goto:" + PlaywrightOutlookBrowser.OutlookMailUrl, state.Actions);
        // La vía del menú evita el respaldo: la URL de cierre no se navega.
        Assert.DoesNotContain("goto:" + PlaywrightOutlookBrowser.MicrosoftLogoutUrl, state.Actions);
    }

    /// <summary>
    /// S179: sin el toggle, el menú se abre con el avatar <c>#mectrl_headerPicture</c>; sin la opción de
    /// otra cuenta a la vista, se pulsa el botón de cierre <c>#mectrl_body_signOut</c>. RED: hoy tampoco.
    /// </summary>
    [Fact]
    public async Task S179_el_menu_se_abre_desde_el_avatar_y_se_pulsa_el_boton_de_cierre()
    {
        FakeOutlookPageState state = NewState();
        state.VisibleSelectors.Add("#mectrl_headerPicture");
        OpenMenuOnClick(state, "#mectrl_headerPicture", withOtherAccountOption: false);
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.OutlookMailUrl)
            {
                state.Url = "https://login.microsoftonline.com/common/login";
                state.VisibleSelectors.Add("#i0116");
            }
        };
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        OutlookBrowserGate? gate = await browser.SignOutMicrosoftAsync();

        Assert.Equal(OutlookBrowserGate.LoginRequired, gate);
        Assert.Contains("click:#mectrl_headerPicture", state.Actions);
        Assert.Contains("click:#mectrl_body_signOut", state.Actions);
        Assert.DoesNotContain(state.Actions, action => action.Contains("different account", StringComparison.Ordinal));
        Assert.DoesNotContain("goto:" + PlaywrightOutlookBrowser.MicrosoftLogoutUrl, state.Actions);
    }

    /// <summary>
    /// S179: la opción en español («Iniciar sesión con otra cuenta») se pulsa igual que la inglesa.
    /// </summary>
    [Fact]
    public async Task S179_la_opcion_de_otra_cuenta_en_espanol_se_pulsa()
    {
        FakeOutlookPageState state = NewState();
        state.VisibleSelectors.Add("#mectrl_main_toggle");
        state.OnClick = selector =>
        {
            if (selector == "#mectrl_main_toggle")
            {
                state.VisibleSelectors.Add("#mectrl_body_signOut");
                state.VisibleSelectors.Add(OtherAccountOptionEs);
            }
        };
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.OutlookMailUrl)
            {
                state.Url = "https://login.microsoftonline.com/common/login";
                state.VisibleSelectors.Add("#i0116");
            }
        };
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        OutlookBrowserGate? gate = await browser.SignOutMicrosoftAsync();

        Assert.Equal(OutlookBrowserGate.LoginRequired, gate);
        Assert.Contains("click:" + OtherAccountOptionEs, state.Actions);
        Assert.DoesNotContain("click:#mectrl_body_signOut", state.Actions);
    }

    /// <summary>
    /// S179: sin ningún control «mectrl» a la vista, el menú no aparece y el respaldo de la URL de cierre
    /// con su botón (S177/S178) se usa tal como está. (Vecino que debe seguir en pie.)
    /// </summary>
    [Fact]
    public async Task S179_sin_menu_de_la_cuenta_se_usa_el_respaldo_de_la_url()
    {
        FakeOutlookPageState state = NewState();
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.MicrosoftLogoutUrl)
            {
                state.Url = "https://login.microsoftonline.com/common/oauth2/v2.0/logout";
                state.Title = "Sign out";
                state.VisibleSelectors.Add("button:has-text(\"Sign out\")");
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
        Assert.DoesNotContain(state.Actions, action => action.StartsWith("click:#mectrl", StringComparison.Ordinal));
    }

    /// <summary>
    /// S179: el cierre por el menú deja la bitácora limpia — errores vacíos y ninguna línea de ejecución con
    /// correos ni rutas del usuario.
    /// </summary>
    [Fact]
    public async Task S179_el_cierre_por_el_menu_deja_la_bitacora_sin_correos_ni_rutas()
    {
        const string account = "seguros.fonprebel@ejemplo.test";
        FakeOutlookPageState state = NewState();
        state.Title = "Correo de " + account;
        state.VisibleSelectors.Add("#mectrl_main_toggle");
        OpenMenuOnClick(state, "#mectrl_main_toggle", withOtherAccountOption: true);
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.OutlookMailUrl)
            {
                state.Url = "https://login.microsoftonline.com/common/login";
                state.VisibleSelectors.Add("#i0116");
            }
        };
        using Serilog.Core.Logger logger = FonPrebelLogging.CreateConfiguration(_context.Paths).CreateLogger();
        PlaywrightOutlookBrowser browser = NewBrowser(state, logger);

        OutlookBrowserGate? gate = await browser.SignOutMicrosoftAsync();

        Assert.Equal(OutlookBrowserGate.LoginRequired, gate);

        string errors = string.Join('\n', _context.ErrorLogLines());
        string execution = string.Join('\n', _context.ExecutionLogLines());

        Assert.DoesNotContain(account, errors, StringComparison.Ordinal);
        Assert.DoesNotContain("\\", errors, StringComparison.Ordinal);
        Assert.DoesNotContain(account, execution, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------
    // Los marcadores del menú cubren el DOM real que dio el analista (S179).
    // ------------------------------------------------------------------

    [Fact]
    public void S179_los_marcadores_del_menu_de_la_cuenta_cubren_el_DOM_real()
    {
        string[] triggers = OutlookAccountSelectors.AccountMenuTriggers;
        string[] signOut = OutlookAccountSelectors.AccountMenuSignOutButtons;
        string[] otherAccount = OutlookAccountSelectors.AccountMenuOtherAccountOptions;

        Assert.Contains("#mectrl_main_toggle", triggers);
        Assert.Contains("#mectrl_headerPicture", triggers);

        Assert.Contains("#mectrl_body_signOut", signOut);
        Assert.Contains(signOut, marker => marker.Contains("aria-label", StringComparison.Ordinal));
        Assert.Contains(signOut, marker => marker.Contains("Sign out", StringComparison.Ordinal));
        Assert.Contains(signOut, marker => marker.Contains("Cerrar sesión", StringComparison.Ordinal));

        Assert.Contains(otherAccount, marker => marker.Contains("Sign in with a different account", StringComparison.Ordinal));
        Assert.Contains(otherAccount, marker => marker.Contains("Iniciar sesión con otra cuenta", StringComparison.Ordinal));
    }
}
