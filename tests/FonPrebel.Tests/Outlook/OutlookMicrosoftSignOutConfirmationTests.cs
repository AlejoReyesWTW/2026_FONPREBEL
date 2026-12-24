using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S178 (spec 0.71, §2.30 r53): la página de cierre de sesión de Microsoft es una **confirmación con botón**
/// —título «Sign out»/«Cerrar sesión», <c>fShowButtons</c> y un envío a <c>logoutsession</c>—, y la
/// redirección de esa página puede abortar la navegación siguiente a Outlook. El cierre, por eso: pulsa el
/// botón visible de la página (en español o en inglés) y espera a que termine; si no hay botón, sigue igual
/// (el envío es automático); ante una navegación abortada reintenta **una** vez en vez de rendirse; y si el
/// cierre no se pudo hacer, la causa real queda en la bitácora de errores —tipo y mensaje saneados, sin
/// correos ni rutas— en vez de perderse en silencio (que fue lo que impidió diagnosticar el 24/12/2026,
/// 12:50: «Reingreso de la sesión de Outlook: La sesión de Microsoft no se pudo cerrar…» en un segundo).
/// </summary>
public sealed class OutlookMicrosoftSignOutConfirmationTests : IDisposable
{
    private const string Account = "seguros.fonprebel@ejemplo.test";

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

    // ------------------------------------------------------------------
    // El botón de la página de confirmación del cierre (S178).
    // ------------------------------------------------------------------

    /// <summary>
    /// S178: la página de cierre con un botón visible («Cerrar sesión» en español, «Sign out» en inglés) ⇒
    /// el botón se pulsa y después se espera el resultado (vuelta a Outlook con el asentamiento de S175).
    /// RED: hoy el cierre no pulsa nada —navega y ya—, y la página de confirmación se queda sin resolver.
    /// </summary>
    [Theory]
    [InlineData("button:has-text(\"Cerrar sesión\")")]
    [InlineData("button:has-text(\"Sign out\")")]
    public async Task S178_la_pagina_de_cierre_con_boton_visible_se_pulsa_y_se_espera_su_resultado(string buttonSelector)
    {
        FakeOutlookPageState state = NewState();
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.MicrosoftLogoutUrl)
            {
                state.Url = "https://login.microsoftonline.com/common/oauth2/v2.0/logout";
                state.Title = "Cerrar sesión";
                state.VisibleSelectors.Add(buttonSelector);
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
        Assert.Contains("click:" + buttonSelector, state.Actions);
        // El botón se pulsa en la página de cierre, antes de volver a Outlook.
        Assert.Contains("goto:" + PlaywrightOutlookBrowser.MicrosoftLogoutUrl, state.Actions);
        Assert.Contains("goto:" + PlaywrightOutlookBrowser.OutlookMailUrl, state.Actions);
        Assert.True(
            state.Actions.IndexOf("click:" + buttonSelector)
            < state.Actions.IndexOf("goto:" + PlaywrightOutlookBrowser.OutlookMailUrl),
            "El botón de la página de cierre debe pulsarse antes de volver a Outlook.");
    }

    /// <summary>
    /// S178: el botón primario enviable de la página de cierre (<c>#idSIButton9</c>) también se pulsa cuando
    /// es el único visible —la página de confirmación lo usa para resolver el POST a <c>logoutsession</c>—.
    /// RED: hoy tampoco se pulsa.
    /// </summary>
    [Fact]
    public async Task S178_el_boton_primario_de_la_pagina_de_cierre_se_pulsa_cuando_es_el_unico_visible()
    {
        FakeOutlookPageState state = NewState();
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.MicrosoftLogoutUrl)
            {
                state.Url = "https://login.microsoftonline.com/common/oauth2/v2.0/logout";
                state.Title = "Sign out";
                state.VisibleSelectors.Add("#idSIButton9");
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
        Assert.Contains("click:#idSIButton9", state.Actions);
    }

    /// <summary>
    /// S178: la página de cierre sin botón visible —el envío a <c>logoutsession</c> es automático— sigue
    /// igual: sin clics, se vuelve a Outlook y la pantalla decide. (Vecino que debe seguir en pie.)
    /// </summary>
    [Fact]
    public async Task S178_la_pagina_de_cierre_sin_boton_sigue_igual()
    {
        FakeOutlookPageState state = NewState();
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.MicrosoftLogoutUrl)
            {
                state.Url = "https://login.microsoftonline.com/common/oauth2/v2.0/logoutsession";
                state.Title = "Cerrar sesión";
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
        Assert.DoesNotContain(state.Actions, action => action.StartsWith("click:", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------
    // La navegación abortada se tolera con un reintento único (S178).
    // ------------------------------------------------------------------

    /// <summary>
    /// S178: la redirección del propio cierre de sesión puede abortar la navegación siguiente a Outlook
    /// (<c>net::ERR_ABORTED</c>) ⇒ se espera un instante, se reintenta **una** vez y el cierre sigue hasta
    /// su resultado; no se convierte en «no se pudo cerrar». RED: hoy esa excepción cae en el captura
    /// silencioso y el cierre devuelve nulo en un segundo.
    /// </summary>
    [Fact]
    public async Task S178_la_navegacion_abortada_se_reintenta_una_vez_y_el_cierre_sigue()
    {
        FakeOutlookPageState state = NewState();
        int aborts = 0;
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.MicrosoftLogoutUrl)
            {
                state.Url = "https://login.microsoftonline.com/common/oauth2/v2.0/logoutsession";
            }
            else if (url == PlaywrightOutlookBrowser.OutlookMailUrl)
            {
                if (aborts == 0)
                {
                    aborts++;
                    throw new PlaywrightException(
                        "net::ERR_ABORTED; la redirección del cierre de sesión interrumpió la navegación");
                }

                state.Url = "https://login.microsoftonline.com/common/login";
                state.VisibleSelectors.Add("#i0116");
            }
        };
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        OutlookBrowserGate? gate = await browser.SignOutMicrosoftAsync();

        Assert.Equal(OutlookBrowserGate.LoginRequired, gate);
        Assert.Equal(
            2,
            state.Actions.Count(action => action == "goto:" + PlaywrightOutlookBrowser.OutlookMailUrl));
    }

    /// <summary>
    /// S178: una navegación abortada se reintenta **una** vez, no en bucle: si el reintento también se
    /// aborta, el fallo sube —y con él la causa real a la bitácora— en vez de insistir para siempre.
    /// </summary>
    [Fact]
    public async Task S178_la_navegacion_abortada_no_se_reintenta_mas_de_una_vez()
    {
        FakeOutlookPageState state = NewState();
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.MicrosoftLogoutUrl)
            {
                state.Url = "https://login.microsoftonline.com/common/oauth2/v2.0/logoutsession";
            }
            else if (url == PlaywrightOutlookBrowser.OutlookMailUrl)
            {
                throw new PlaywrightException("net::ERR_ABORTED; navegación interrumpida de nuevo");
            }
        };
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        OutlookBrowserGate? gate = await browser.SignOutMicrosoftAsync();

        Assert.Null(gate);
        Assert.Equal(
            2,
            state.Actions.Count(action => action == "goto:" + PlaywrightOutlookBrowser.OutlookMailUrl));
    }

    // ------------------------------------------------------------------
    // La causa real queda en la bitácora de errores (S178).
    // ------------------------------------------------------------------

    /// <summary>
    /// S178: si el cierre falla de verdad —la red no llega al extremo de cierre—, la bitácora de errores
    /// lleva la excepción real, saneada: el tipo y el mensaje, sin correos y sin rutas del usuario. RED:
    /// hoy la causa se pierde en silencio —el captura la traga sin registrar nada—.
    /// </summary>
    [Fact]
    public async Task S178_si_el_cierre_falla_la_bitacora_de_errores_lleva_la_excepcion_real_saneada()
    {
        FakeOutlookPageState state = NewState();
        state.OnGoto = url =>
        {
            if (url == PlaywrightOutlookBrowser.MicrosoftLogoutUrl)
            {
                throw new TimeoutException(
                    "la red no llega al extremo de cierre para "
                    + Account + " en C:\\Users\\Alguien\\perfil de Edge");
            }
        };
        using Serilog.Core.Logger logger = FonPrebelLogging.CreateConfiguration(_context.Paths).CreateLogger();
        PlaywrightOutlookBrowser browser = NewBrowser(state, logger);

        OutlookBrowserGate? gate = await browser.SignOutMicrosoftAsync();

        Assert.Null(gate);

        string errors = string.Join('\n', _context.ErrorLogLines());
        Assert.Contains("TimeoutException", errors, StringComparison.Ordinal);
        Assert.Contains("la red no llega al extremo de cierre", errors, StringComparison.Ordinal);
        Assert.DoesNotContain(Account, errors, StringComparison.Ordinal);
        Assert.DoesNotContain("\\", errors, StringComparison.Ordinal);
    }
}
