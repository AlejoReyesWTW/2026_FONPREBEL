using System.Windows;
using System.Windows.Media;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// Ayudas de árbol visual para las pruebas de pantalla: medir y arreglar una vista como hace WPF al
/// mostrarla, buscar descendientes por tipo y saber si un elemento está dentro de otro.
/// </summary>
internal static class VisualTreeSearch
{
    /// <summary>Mide y arregla el elemento: recién ahí se aplican las plantillas de sus hijos.</summary>
    internal static void Realize(FrameworkElement view, double width = 1180, double height = 760)
    {
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
    }

    /// <summary>Todos los descendientes visuales del tipo pedido, en profundidad.</summary>
    internal static IEnumerable<T> Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is T match)
            {
                yield return match;
            }

            foreach (T descendant in Find<T>(child))
            {
                yield return descendant;
            }
        }
    }

    /// <summary>Verdadero cuando <paramref name="element"/> cuelga visualmente de <paramref name="ancestor"/>.</summary>
    internal static bool IsInside(DependencyObject element, DependencyObject ancestor)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }
}
