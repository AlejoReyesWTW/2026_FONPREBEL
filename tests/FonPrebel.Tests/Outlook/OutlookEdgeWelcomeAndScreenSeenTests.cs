using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S174 (T121, spec 0.67): el reconocimiento de la pantalla de bienvenida de Edge en el camino del descarte
/// y el diagnóstico de «qué se vio» cuando la pantalla queda sin reconocer. Tras el descarte, si la ventana
/// quedó en la bienvenida de Edge (por su DOM real: dirección, título y botones), la aplicación la cierra
/// sola —el mecanismo de S169, reutilizado— y vuelve a navegar a Outlook, para que el ingreso aparezca de
/// verdad; y cuando ninguna pantalla se reconoce, el diagnóstico dice qué se vio de forma corta y sin
/// datos sensibles (sin correos, sin rutas del usuario, sin la contraseña). Ninguna prueba abre Edge:
/// el navegador corre sobre una página de Playwright de mentira.
/// </summary>
public sealed class OutlookEdgeWelcomeAndScreenSeenTests : IDisposable
{
    private static readonly TimeSpan StepTimeout = TimeSpan.FromMilliseconds(150);

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(1);

    private readonly TempDirectory _files = new();

    public void Dispose() => _files.Dispose();

    private PlaywrightOutlookBrowser NewBrowser(FakeOutlookPageState state)
    {
        IPage page = FakePlaywrightPage.Create(state);

        return new PlaywrightOutlookBrowser(
            Path.Combine(_files.Path, "perfil"),
            page,
            stepTimeout: StepTimeout,
            pollInterval: PollInterval);
    }

    /// <summary>
    /// S174: si lo que se ve es la pantalla de bienvenida de Edge, se la cierra sola (el botón de no
    /// importar de S169) y se vuelve a navegar a Outlook web.
    /// </summary>
    [Fact]
    public async Task S174_si_la_pantalla_es_la_bienvenida_de_edge_se_cierra_y_se_vuelve_a_navegar_a_outlook()
    {
        FakeOutlookPageState state = new()
        {
            Url = "edge://welcome/",
            Title = "Bienvenido a Microsoft Edge",
        };
        state.VisibleSelectors.Add("button:has-text(\"Comenzar\")");
        state.VisibleSelectors.Add("[aria-label=\"No ahora\"]");
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        await browser.OpenTailAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        // La bienvenida se cerró sola (S169) y la ventana volvió a Outlook web.
        Assert.Contains("click:[aria-label=\"No ahora\"]", state.Actions, StringComparer.Ordinal);
        Assert.Contains($"goto:{PlaywrightOutlookBrowser.OutlookMailUrl}", state.Actions, StringComparer.Ordinal);
    }

    /// <summary>
    /// S174: si la pantalla ya es reconocible —el ingreso de Outlook, por ejemplo— no se toca nada: la
    /// recuperación de la bienvenida no navega de vuelta ni vuelve a pulsar botones.
    /// </summary>
    [Fact]
    public async Task S174_si_la_pantalla_ya_se_reconoce_no_se_toca_nada()
    {
        FakeOutlookPageState state = new()
        {
            Url = "https://login.microsoftonline.com/common/login",
            Title = "Iniciar sesión",
        };
        state.VisibleSelectors.Add("#i0116");
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        await browser.OpenTailAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.DoesNotContain(state.Actions, action => action.StartsWith("goto:", StringComparison.Ordinal));
        Assert.DoesNotContain(state.Actions, action => action.StartsWith("click:", StringComparison.Ordinal));
    }

    /// <summary>
    /// S174: si la bienvenida de Edge no se deja cerrar (sin botón de no importar), el diagnóstico deja qué
    /// se vio —el botón propio de la bienvenida que sí se vio— y sin datos sensibles.
    /// </summary>
    [Fact]
    public async Task S174_cuando_la_bienvenida_no_se_deja_cerrar_el_diagnostico_dice_que_se_vio()
    {
        FakeOutlookPageState state = new()
        {
            Url = "edge://welcome/",
            Title = "Bienvenido a Microsoft Edge",
        };
        state.VisibleSelectors.Add("button:has-text(\"Comenzar\")");
        PlaywrightOutlookBrowser browser = NewBrowser(state);

        await browser.OpenTailAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        OutlookScreenSnapshot? seen = browser.LastScreen;

        Assert.NotNull(seen);
        Assert.Equal(OutlookBrowserGate.Unknown, seen.Gate);
        Assert.Contains("el botón Comenzar", seen.Labels, StringComparer.Ordinal);

        string description = PlaywrightOutlookBrowser.DescribeSeenScreen(seen.Title, seen.Url, seen.Labels.Count > 0 ? seen.Labels[0] : null);

        Assert.Contains("se vio «el botón Comenzar»", description, StringComparison.Ordinal);
        Assert.DoesNotContain("@", description, StringComparison.Ordinal);
        Assert.DoesNotContain("\\", description, StringComparison.Ordinal);
    }

    /// <summary>
    /// S174: el diagnóstico de lo que se vio es corto y seguro: el correo queda enmascarado, la dirección
    /// queda reducida a su dominio y ningún dato del usuario viaja al mensaje.
    /// </summary>
    [Theory]
    [InlineData(
        "Panel raro de seguros.fonprebel@ejemplo.test",
        "https://paginarara.ejemplo/panel?correo=seguros.fonprebel@ejemplo.test",
        "el botón Comenzar",
        "título «Panel raro de usuario@dominio», sitio paginarara.ejemplo, se vio «el botón Comenzar»")]
    [InlineData(
        "Página sin título útil",
        "edge://welcome/",
        null,
        "título «Página sin título útil», sitio edge://welcome, ninguno de los marcadores esperados")]
    [InlineData(
        "   ",
        "https://paginarara.ejemplo/panel",
        "el campo de la cuenta",
        "sitio paginarara.ejemplo, se vio «el campo de la cuenta»")]
    public void S174_el_diagnostico_de_lo_que_se_vio_es_corto_y_sin_datos_sensibles(
        string title,
        string url,
        string? seen,
        string expected)
    {
        Assert.Equal(expected, PlaywrightOutlookBrowser.DescribeSeenScreen(title, url, seen));
    }

    /// <summary>S174: un título que trae una ruta del usuario no llega al diagnóstico.</summary>
    [Fact]
    public void S174_el_titulo_con_rutas_del_usuario_no_llega_al_diagnostico()
    {
        string description = PlaywrightOutlookBrowser.DescribeSeenScreen(
            "Página rara C:\\Users\\PedraJh\\algo",
            "https://paginarara.ejemplo/panel",
            null);

        Assert.Equal("sitio paginarara.ejemplo, ninguno de los marcadores esperados", description);
    }
}
