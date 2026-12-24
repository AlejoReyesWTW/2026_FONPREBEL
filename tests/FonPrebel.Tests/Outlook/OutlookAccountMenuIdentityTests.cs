using System.IO;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S180 (T127, spec 0.73): la identidad oficial de la sesión se lee del <b>menú de la cuenta de Outlook</b>,
/// con el DOM real que capturó el analista —el control «mectrl» de Microsoft—:
/// <c>#mectrl_main_toggle</c> (o el botón/ancestro del avatar <c>#mectrl_headerPicture</c> cuando falta el
/// primero) abre el menú, y dentro el elemento dedicado <c>#mectrl_currentAccount_secondary</c> muestra el
/// correo completo de la sesión (la elipsis es sólo CSS). La lectura cierra el menú con Escape, es de mejor
/// esfuerzo y nunca inventa una cuenta: sin menú o sin dirección legible, el resultado es nulo.
/// </summary>
public sealed class OutlookAccountMenuIdentityTests : IDisposable
{
    private const string SessionAddress = "Jhonatan.Pedraza@willistowerswatson.com";
    private const string IdentityElement = "#mectrl_currentAccount_secondary";

    private readonly TempDirectory _files = new();

    public void Dispose() => _files.Dispose();

    private PlaywrightOutlookBrowser NewBrowser(FakeOutlookPageState state)
    {
        IPage page = FakePlaywrightPage.Create(state);

        return new PlaywrightOutlookBrowser(
            Path.Combine(_files.Path, "perfil"),
            page,
            logger: null,
            stepTimeout: TimeSpan.FromMilliseconds(150),
            pollInterval: TimeSpan.FromMilliseconds(1),
            hostSettle: TimeSpan.FromMilliseconds(60));
    }

    private static FakeOutlookPageState NewState() => new()
    {
        Url = "https://outlook.cloud.microsoft/mail/",
        Title = "Outlook",
    };

    /// <summary>El menú abre al pulsar el disparador dado: aparece el elemento de la identidad.</summary>
    private static void OpenMenuOnClick(FakeOutlookPageState state, string trigger)
    {
        state.OnClick = selector =>
        {
            if (selector == trigger)
            {
                state.VisibleSelectors.Add(IdentityElement);
            }
        };
    }

    [Fact]
    public async Task S180_el_menu_se_abre_con_el_toggle_y_la_identidad_se_lee_de_su_elemento()
    {
        FakeOutlookPageState state = NewState();
        state.VisibleSelectors.Add("#mectrl_main_toggle");
        OpenMenuOnClick(state, "#mectrl_main_toggle");
        state.ElementTexts[IdentityElement] = SessionAddress;
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        string? identity = await browser.ReadSignedInAccountIdentityAsync();

        // La dirección completa sale del elemento dedicado del DOM real del analista.
        Assert.Equal(SessionAddress, identity);
        Assert.Contains("click:#mectrl_main_toggle", state.Actions);
    }

    [Fact]
    public async Task S180_sin_toggle_el_menu_se_abre_desde_el_avatar_y_la_lectura_llega_igual()
    {
        FakeOutlookPageState state = NewState();
        state.VisibleSelectors.Add("#mectrl_headerPicture");
        OpenMenuOnClick(state, "#mectrl_headerPicture");
        state.ElementTexts[IdentityElement] = SessionAddress;
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        string? identity = await browser.ReadSignedInAccountIdentityAsync();

        Assert.Equal(SessionAddress, identity);
        Assert.Contains("click:#mectrl_headerPicture", state.Actions);
    }

    [Fact]
    public async Task S180_la_lectura_cierra_el_menu_con_escape()
    {
        FakeOutlookPageState state = NewState();
        state.VisibleSelectors.Add("#mectrl_main_toggle");
        OpenMenuOnClick(state, "#mectrl_main_toggle");
        state.ElementTexts[IdentityElement] = SessionAddress;
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        await browser.ReadSignedInAccountIdentityAsync();

        // El menú queda cerrado: la lectura pulsa Escape sobre la página.
        Assert.Contains("Escape", state.DocumentKeys);
    }

    [Fact]
    public async Task S180_sin_menu_de_cuenta_la_lectura_no_inventa_identidad()
    {
        FakeOutlookPageState state = NewState();
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        string? identity = await browser.ReadSignedInAccountIdentityAsync();

        Assert.Null(identity);
    }

    [Fact]
    public async Task S180_el_disparador_que_no_abre_el_menu_deja_pasar_al_siguiente()
    {
        FakeOutlookPageState state = NewState();
        // El toggle está a la vista pero su clic no abre el menú: el avatar sí.
        state.VisibleSelectors.Add("#mectrl_main_toggle");
        state.VisibleSelectors.Add("#mectrl_headerPicture");
        OpenMenuOnClick(state, "#mectrl_headerPicture");
        state.ElementTexts[IdentityElement] = SessionAddress;
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        string? identity = await browser.ReadSignedInAccountIdentityAsync();

        Assert.Equal(SessionAddress, identity);
        Assert.Contains("click:#mectrl_main_toggle", state.Actions);
        Assert.Contains("click:#mectrl_headerPicture", state.Actions);
    }

    [Fact]
    public async Task S180_el_elemento_sin_direccion_legible_no_inventa_cuenta()
    {
        FakeOutlookPageState state = NewState();
        state.VisibleSelectors.Add("#mectrl_main_toggle");
        OpenMenuOnClick(state, "#mectrl_main_toggle");
        state.ElementTexts[IdentityElement] = "Mi cuenta";
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        string? identity = await browser.ReadSignedInAccountIdentityAsync();

        Assert.Null(identity);
        Assert.Contains("Escape", state.DocumentKeys);
    }
}
