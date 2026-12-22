using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Presentation;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S68 (spec 0.32): la 1.0.0 trabaja con rutas locales. La pantalla Configuración ya no muestra la tarjeta
/// SharePoint ni sus campos, y tampoco los nombra en su descripción o en sus leyendas, aun cuando una base
/// anterior conserve filas viejas de SharePoint.
/// </summary>
public sealed class SettingsWithoutSharePointTests
{
    private static readonly string[] ExpectedCardTitles =
    [
        "Correo y credenciales",
        "Lectura de la BASE y completado de la PLANILLA DE COBROS",
        "Carpetas de PDFs y Reportes de salida",
        "Intervalos y concurrencia",
    ];

    [Fact]
    public async Task The_configuration_cards_no_longer_include_sharepoint()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        Assert.Equal(ExpectedCardTitles, context.Settings.Cards.Select(card => card.Title).ToArray());
        Assert.All(
            context.Settings.Cards,
            card => Assert.DoesNotContain("SharePoint", card.Title, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_description_does_not_mention_sharepoint()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        Assert.DoesNotContain("SharePoint", context.Settings.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task No_field_in_the_screen_belongs_to_sharepoint()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        await context.SeedLegacyRowAsync("SharePoint.TenantId", "tenant-viejo");
        await context.SeedLegacyRowAsync("SharePoint.ClientId", "client-viejo");
        await context.LoadAsync();

        Assert.DoesNotContain(
            context.Settings.AllFields,
            field => field.Label.Contains("SharePoint", StringComparison.OrdinalIgnoreCase)
                || field.Label is "Tenant ID" or "Client ID");
        Assert.All(
            context.Settings.AllFields,
            field => Assert.DoesNotContain("SharePoint", field.Label, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_rendered_screen_has_no_sharepoint_card_or_texts()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        string[] texts = StaTest.Run(() =>
        {
            foreach (SettingsSectionViewModel card in context.Settings.Cards)
            {
                card.IsExpanded = true;
            }

            SettingsView view = new() { DataContext = context.Settings, Width = 1180, Height = 760 };
            view.Measure(new Size(1180, 760));
            view.Arrange(new Rect(0, 0, 1180, 760));
            view.UpdateLayout();

            return FindVisualChildren<TextBlock>(view)
                .Where(label => label.Visibility == Visibility.Visible && !string.IsNullOrWhiteSpace(label.Text))
                .Select(label => label.Text)
                .ToArray();
        });

        Assert.DoesNotContain(texts, text => text.Contains("SharePoint", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(texts, text => text.Contains("Tenant ID", StringComparison.Ordinal));
        Assert.DoesNotContain(texts, text => text.Contains("Client ID", StringComparison.Ordinal));
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is T match)
            {
                yield return match;
            }

            foreach (T descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }
}
