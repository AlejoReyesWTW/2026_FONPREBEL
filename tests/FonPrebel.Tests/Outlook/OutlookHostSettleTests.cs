using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S175 (T122, spec 0.68): el atajo del host de Outlook —la regla de S78/T26 que da la sesión por activa
/// cuando la ventana está en un host de Outlook web sin pantalla de ingreso— sólo cuenta con la página
/// cargada (<c>document.readyState == "complete"</c>) y con la dirección estable durante la ventana de
/// asentamiento; después de un descarte la ventana es más larga, porque la redirección al ingreso puede
/// tardar. Mientras la página sigue redirigiendo —la dirección todavía es de Outlook pero el servidor
/// responde con la redirección al ingreso— el atajo no da la sesión por activa. Ninguna prueba abre Edge:
/// el navegador corre sobre una página de Playwright de mentira.
/// </summary>
public sealed class OutlookHostSettleTests : IDisposable
{
    private readonly TempDirectory _files = new();

    public void Dispose() => _files.Dispose();

    private PlaywrightOutlookBrowser NewBrowser(FakeOutlookPageState state, TimeSpan? hostSettle = null)
    {
        IPage page = FakePlaywrightPage.Create(state);

        return new PlaywrightOutlookBrowser(
            Path.Combine(_files.Path, "perfil"),
            page,
            stepTimeout: TimeSpan.FromMilliseconds(150),
            pollInterval: TimeSpan.FromMilliseconds(1),
            hostSettle: hostSettle);
    }

    /// <summary>
    /// S175: tras descartar la sesión, con la página aún redirigiendo (dirección de Outlook pero sin
    /// pantalla de ingreso todavía) el gate no es SessionActive: se espera, y cuando la pantalla de
    /// ingreso llega el gate es LoginRequired y el ingreso sigue.
    /// </summary>
    [Fact]
    public async Task S175_mientras_la_pagina_sigue_redirigiendo_el_atajo_del_host_no_da_la_sesion_por_activa()
    {
        FakeOutlookPageState state = new()
        {
            Url = "https://outlook.cloud.microsoft/mail/",
            Title = "Outlook",
        };
        PlaywrightOutlookBrowser browser = NewBrowser(state, hostSettle: TimeSpan.FromMilliseconds(100));

        // El descarte alarga la ventana de asentamiento de este navegador: la redirección puede tardar.
        await browser.DiscardSessionAsync();

        // La redirección al ingreso aterriza mientras la ventana todavía está en el host de Outlook.
        _ = Task.Run(async () =>
        {
            await Task.Delay(10);
            state.Url = "https://login.microsoftonline.com/common/login";
            state.VisibleSelectors.Add("#i0116");
        });

        OutlookBrowserGate gate = await browser.InspectAsync();

        Assert.NotEqual(OutlookBrowserGate.SessionActive, gate);

        // Cuando la pantalla de ingreso llega, el gate es LoginRequired y el ingreso sigue.
        gate = await browser.InspectAsync();

        Assert.Equal(OutlookBrowserGate.LoginRequired, gate);
    }

    /// <summary>S175: el atajo legítimo se conserva —página cargada en el host de Outlook, sin campos de ingreso—.</summary>
    [Fact]
    public async Task S175_con_la_pagina_cargada_en_el_host_de_outlook_y_sin_campos_de_ingreso_la_sesion_esta_activa()
    {
        FakeOutlookPageState state = new()
        {
            Url = "https://outlook.cloud.microsoft/mail/",
            Title = "Outlook",
        };
        PlaywrightOutlookBrowser browser = NewBrowser(state, hostSettle: TimeSpan.FromMilliseconds(60));

        OutlookBrowserGate gate = await browser.InspectAsync();

        Assert.Equal(OutlookBrowserGate.SessionActive, gate);
    }

    /// <summary>S175: sin la página cargada, el atajo del host no da la sesión por activa.</summary>
    [Fact]
    public async Task S175_la_pagina_que_no_termino_de_cargar_no_da_la_sesion_por_activa()
    {
        FakeOutlookPageState state = new()
        {
            Url = "https://outlook.cloud.microsoft/mail/",
            Title = "Outlook",
            ReadyStateComplete = false,
        };
        PlaywrightOutlookBrowser browser = NewBrowser(state, hostSettle: TimeSpan.FromMilliseconds(60));

        OutlookBrowserGate gate = await browser.InspectAsync();

        Assert.Equal(OutlookBrowserGate.Unknown, gate);
    }
}
