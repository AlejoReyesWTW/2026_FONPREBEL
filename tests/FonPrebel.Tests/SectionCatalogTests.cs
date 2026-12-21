using FonPrebel.Presentation.Navigation;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;

namespace FonPrebel.Tests;

/// <summary>
/// Fija S16 con el ajuste de S141: la barra lateral tiene seis secciones, en el orden y con los títulos del
/// negocio. «Inicio de sesión» sale del menú —en esta versión no va— pero su vista y su ViewModel siguen en
/// el código, listos para activarlos más adelante sin volver a escribirlos.
/// </summary>
public sealed class SectionCatalogTests
{
    private static readonly string[] ExpectedKeys =
    {
        "execution",
        "history",
        "logs",
        "settings",
        "metrics",
        "connections",
    };

    private static readonly string[] ExpectedTitles =
    {
        "Ejecución",
        "Historial y reportes",
        "Logs",
        "Configuración",
        "Métricas",
        "Conexiones",
    };

    [Fact]
    public void Sections_contains_exactly_six_sections()
    {
        Assert.Equal(6, SectionCatalog.Sections.Count);
    }

    [Fact]
    public void Sections_keep_the_order_required_by_the_spec()
    {
        string[] keys = SectionCatalog.Sections.Select(section => section.Key).ToArray();

        Assert.Equal(ExpectedKeys, keys);
    }

    [Fact]
    public void Sections_show_the_business_titles()
    {
        string[] titles = SectionCatalog.Sections.Select(section => section.Title).ToArray();

        Assert.Equal(ExpectedTitles, titles);
    }

    [Fact]
    public void Every_section_in_the_menu_is_enabled()
    {
        Assert.All(
            SectionCatalog.Sections,
            section => Assert.True(section.IsEnabled, $"La sección '{section.Key}' debe estar habilitada."));
    }

    [Fact]
    public void Section_keys_are_unique()
    {
        IReadOnlyList<SectionDefinition> sections = SectionCatalog.Sections;
        int distinctKeys = sections.Select(section => section.Key).Distinct(StringComparer.Ordinal).Count();

        Assert.Equal(sections.Count, distinctKeys);
    }

    [Fact]
    public void The_footer_has_no_sections_after_removing_the_login_entry()
    {
        Assert.Empty(SectionCatalog.FooterSectionKeys);
    }

    [Fact]
    public void The_login_section_is_not_in_the_menu_and_its_view_and_view_model_remain_in_the_code()
    {
        Assert.DoesNotContain(SectionCatalog.Sections, section => section.Key == "login");
        Assert.DoesNotContain(
            SectionCatalog.Sections,
            section => string.Equals(section.Title, "Inicio de sesión", StringComparison.OrdinalIgnoreCase));

        Assert.NotNull(typeof(LoginView));
        Assert.NotNull(typeof(LoginViewModel));

        LoginViewModel login = new();
        Assert.Equal("login", login.SectionKey);
        Assert.Equal("Inicio de sesión", login.Title);
    }

    [Fact]
    public void The_startup_section_is_a_menu_section_and_never_login()
    {
        string startup = SectionCatalog.DefaultSectionKey;

        Assert.Equal("execution", startup);
        Assert.NotEqual("login", startup);
        Assert.Contains(SectionCatalog.Sections, section => section.Key == startup);
    }
}
