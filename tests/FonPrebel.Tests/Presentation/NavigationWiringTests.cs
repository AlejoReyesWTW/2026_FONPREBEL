using System.Collections;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using FonPrebel.Presentation.Navigation;
using FonPrebel.Presentation.ViewModels;
using Wpf.Ui.Controls;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S16, cableado del clic: la barra lateral no navegaba porque el ítem se buscaba recorriendo el árbol
/// visual desde el origen del evento. Estas pruebas construyen los ítems reales y comprueban que cada
/// sección lleva su clave en <c>Tag</c>, que están las seis secciones en el orden del spec, que el pie ya
/// no tiene la entrada de Inicio de sesión (S141) y que activar un ítem navega a esa sección.
/// </summary>
public sealed class NavigationWiringTests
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

    [Fact]
    public void Items_keep_the_catalog_order_with_the_section_key_in_the_tag()
    {
        StaTest.Run(() =>
        {
            (ArrayList menu, ArrayList footer, _) = BuildItems();

            string[] menuKeys = Tags(menu);

            Assert.Equal(ExpectedKeys, menuKeys);
            Assert.DoesNotContain(footer.Cast<NavigationViewItem>(), item => item.Tag is string);
        });
    }

    [Fact]
    public void Every_item_shows_the_business_title_and_the_catalog_enabled_state()
    {
        StaTest.Run(() =>
        {
            (ArrayList menu, _, _) = BuildItems();

            NavigationViewItem[] items = menu.Cast<NavigationViewItem>().ToArray();

            Assert.Equal(6, items.Length);
            Assert.All(items, item => Assert.IsType<SymbolIcon>(item.Icon));

            foreach (SectionDefinition section in SectionCatalog.Sections)
            {
                NavigationViewItem item = items.Single(candidate => (string?)candidate.Tag == section.Key);

                Assert.Equal(section.Title, item.Content);
                Assert.Equal(section.IsEnabled, item.IsEnabled);
            }
        });
    }

    [Fact]
    public void The_sidebar_has_no_login_entry()
    {
        StaTest.Run(() =>
        {
            (ArrayList menu, ArrayList footer, _) = BuildItems();

            NavigationViewItem[] items = menu.Cast<NavigationViewItem>()
                .Concat(footer.Cast<NavigationViewItem>())
                .ToArray();

            Assert.DoesNotContain(items, item => (string?)item.Tag == "login");
            Assert.DoesNotContain(
                items,
                item => string.Equals(item.Content as string, "Inicio de sesión", StringComparison.OrdinalIgnoreCase));
        });
    }

    [Fact]
    public void The_footer_shows_the_app_name_and_the_version_read_from_the_assembly()
    {
        StaTest.Run(() =>
        {
            (_, ArrayList footer, _) = BuildItems();

            NavigationViewItem version = Assert.IsType<NavigationViewItem>(Assert.Single(footer));

            Assert.Equal(ExpectedFooterVersionText(), version.Content);
        });
    }

    [Fact]
    public void The_footer_version_element_is_not_navigable()
    {
        StaTest.Run(() =>
        {
            (_, ArrayList footer, List<string> navigated) = BuildItems();

            NavigationViewItem version = Assert.IsType<NavigationViewItem>(Assert.Single(footer));

            Assert.False(version.IsEnabled);
            Assert.Null(version.Tag);
            Assert.Null(version.Icon);

            using HwndSource source = new(new HwndSourceParameters("FonPrebel.Tests.Version")
            {
                Width = 1,
                Height = 1,
            });

            version.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonUpEvent,
            });
            version.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent,
            });

            Assert.Empty(navigated);
        });
    }

    [Fact]
    public void The_window_starts_in_the_default_section_and_never_in_login()
    {
        MainWindowViewModel viewModel = new(new SectionViewModel[]
        {
            new StubSection("execution", "Ejecución"),
            new StubSection("history", "Historial y reportes"),
            new StubSection("logs", "Logs"),
            new StubSection("settings", "Configuración"),
            new StubSection("metrics", "Métricas"),
            new StubSection("connections", "Conexiones"),
            new LoginViewModel(),
        });

        Assert.Equal("execution", viewModel.CurrentSection.SectionKey);
        Assert.NotEqual("login", viewModel.CurrentSection.SectionKey);
        Assert.DoesNotContain(viewModel.Sections, section => section.Key == "login");
    }

    [Fact]
    public void Clicking_a_section_item_navigates_to_that_section()
    {
        StaTest.Run(() =>
        {
            List<string> navigated = new();
            SectionNavigationBinder binder = new(navigated.Add);
            NavigationViewItem settings = binder.CreateItem(Section("settings"));

            settings.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonUpEvent,
            });

            Assert.Equal(new[] { "settings" }, navigated);
        });
    }

    [Fact]
    public void Clicking_a_disabled_item_does_not_navigate()
    {
        StaTest.Run(() =>
        {
            List<string> navigated = new();
            SectionNavigationBinder binder = new(navigated.Add);
            NavigationViewItem disabled = binder.CreateItem(
                new SectionDefinition("login", "Inicio de sesión", SymbolRegular.ContactCard24, IsEnabled: false));

            disabled.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonUpEvent,
            });

            Assert.Empty(navigated);
        });
    }

    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Space)]
    public void Activating_an_item_with_the_keyboard_navigates_the_same_way(Key key)
    {
        StaTest.Run(() =>
        {
            List<string> navigated = new();
            SectionNavigationBinder binder = new(navigated.Add);
            NavigationViewItem connections = binder.CreateItem(Section("connections"));

            using HwndSource source = new(new HwndSourceParameters("FonPrebel.Tests.Keyboard")
            {
                Width = 1,
                Height = 1,
            });

            connections.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent,
            });

            Assert.Equal(new[] { "connections" }, navigated);
        });
    }

    [Fact]
    public void An_unknown_key_never_reaches_the_navigation_and_leaves_the_section_untouched()
    {
        StaTest.Run(() =>
        {
            List<string> navigated = new();
            SectionNavigationBinder binder = new(navigated.Add);
            NavigationViewItem item = binder.CreateItem(Section("settings"));
            item.Tag = null;

            item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonUpEvent,
            });

            Assert.Empty(navigated);
        });
    }

    private static (ArrayList Menu, ArrayList Footer, List<string> Navigated) BuildItems()
    {
        List<string> navigated = new();
        SectionNavigationBinder binder = new(navigated.Add);
        ArrayList menu = new();
        ArrayList footer = new();

        SectionNavigationBinder.Build(SectionCatalog.Sections, binder, menu, footer);

        return (menu, footer, navigated);
    }

    private static string[] Tags(IEnumerable items) =>
        items.Cast<NavigationViewItem>().Select(item => (string?)item.Tag ?? string.Empty).ToArray();

    private static SectionDefinition Section(string key) =>
        SectionCatalog.Sections.Single(section => section.Key == key);

    /// <summary>Sección mínima para probar cómo se resuelve la sección inicial del ViewModel.</summary>
    private sealed class StubSection(string key, string title) : SectionViewModel(key, title, string.Empty);

    /// <summary>
    /// Nombre y versión esperados, calculados desde el ensamblado real: la prueba no repite una constante
    /// escrita a mano, así que si el proyecto cambia de versión esto sigue coincidiendo con lo que se ve.
    /// </summary>
    private static string ExpectedFooterVersionText()
    {
        Version? version = typeof(SectionCatalog).Assembly.GetName().Version;

        Assert.NotNull(version);

        string suffix = version!.Revision > 0 ? $".{version.Revision}" : string.Empty;

        return $"Fon Prebel {version.Major}.{version.Minor}.{version.Build}{suffix}";
    }
}
