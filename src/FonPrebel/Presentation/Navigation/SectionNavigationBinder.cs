using System.Collections;
using System.Windows;
using System.Windows.Input;
using Wpf.Ui.Controls;

namespace FonPrebel.Presentation.Navigation;

/// <summary>
/// Cablea cada <see cref="NavigationViewItem"/> de la barra lateral con la clave de su sección. Hay un solo
/// camino de navegación: el clic y el teclado llaman a <see cref="Activate"/>, que lee la clave del
/// <c>Tag</c> del propio ítem.
/// </summary>
/// <remarks>
/// No se recorre el árbol visual ni se usa <c>SelectedItem</c>: en WPF-UI 4.3.0 <c>ItemInvoked</c> no
/// entrega el ítem y el setter de <c>SelectedItem</c> no es accesible, así que cada ítem se cablea a mano.
/// </remarks>
internal sealed class SectionNavigationBinder
{
    private readonly Action<string> _navigate;

    internal SectionNavigationBinder(Action<string> navigate)
    {
        ArgumentNullException.ThrowIfNull(navigate);

        _navigate = navigate;
    }

    /// <summary>
    /// Construye las secciones en el orden del catálogo, con las del pie aparte. Al final del pie va el
    /// nombre y la versión de la aplicación (S141), que no es una sección y no navega a ninguna parte.
    /// </summary>
    internal static void Build(
        IEnumerable<SectionDefinition> sections,
        SectionNavigationBinder binder,
        IList menuItems,
        IList footerItems)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(binder);
        ArgumentNullException.ThrowIfNull(menuItems);
        ArgumentNullException.ThrowIfNull(footerItems);

        foreach (SectionDefinition section in sections)
        {
            bool isFooter = SectionCatalog.FooterSectionKeys.Contains(section.Key, StringComparer.Ordinal);
            IList target = isFooter ? footerItems : menuItems;

            target.Add(binder.CreateItem(section));
        }

        footerItems.Add(CreateVersionItem());
    }

    /// <summary>
    /// S141: el pie de la barra lateral muestra «Fon Prebel &lt;versión&gt;», leída del ensamblado. No es un
    /// elemento navegable: no tiene clave en <c>Tag</c>, no lleva manejadores y queda deshabilitado, así que ni
    /// el mouse ni el teclado pueden abrir ninguna sección desde él.
    /// </summary>
    internal static NavigationViewItem CreateVersionItem() => new()
    {
        Content = AppVersion.Label,
        IsEnabled = false,
    };

    /// <summary>Un ítem con su título, icono, clave en <c>Tag</c> y sus dos formas de activación.</summary>
    internal NavigationViewItem CreateItem(SectionDefinition section)
    {
        ArgumentNullException.ThrowIfNull(section);

        NavigationViewItem item = new()
        {
            Content = section.Title,
            Icon = new SymbolIcon(section.Icon),
            Tag = section.Key,
            IsEnabled = section.IsEnabled,
        };

        item.AddHandler(
            UIElement.MouseLeftButtonUpEvent,
            new MouseButtonEventHandler(OnSectionClicked),
            handledEventsToo: true);

        item.PreviewKeyDown += OnSectionKeyDown;

        return item;
    }

    private void OnSectionClicked(object sender, MouseButtonEventArgs e) => Activate(sender);

    private void OnSectionKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space)
        {
            Activate(sender);
            e.Handled = true;
        }
    }

    /// <summary>Único punto que navega: una sección deshabilitada o sin clave no hace nada.</summary>
    private void Activate(object sender)
    {
        if (sender is NavigationViewItem { IsEnabled: true, Tag: string sectionKey } && sectionKey.Length > 0)
        {
            _navigate(sectionKey);
        }
    }
}
