using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.Views;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// A101: la tarjeta que quedó completa por dentro lleva un borde verde tenue, cálido y difuminado; la vacía y
/// la que está a medias no llevan nada. La prueba lee el efecto resuelto en el árbol visual —color, opacidad y
/// desplazamiento— y no el indicador del ViewModel.
/// </summary>
public sealed class SettingsCardCompletionGlowTests
{
    /// <summary>A101 r11: verde cálido propio del borde completo, lejos del avance y del ámbar.</summary>
    private static readonly Color ExpectedGlowColor = Color.FromRgb(0x4F, 0xB4, 0x77);

    /// <summary>A101 r11: opacidad tenue; por encima de la mitad el halo deja de ser suave.</summary>
    private const double ExpectedGlowOpacity = 0.45;

    /// <summary>A101 r11: el verde vivo del avance y el opaco del inicio deshabilitado, que no se usan acá.</summary>
    private static readonly Color[] ProgressGreens =
    [
        Color.FromRgb(0x10, 0x7C, 0x10),
        Color.FromRgb(0x0F, 0x7B, 0x0F),
        Color.FromRgb(0xA9, 0xC3, 0xA9),
    ];

    /// <summary>A101 r11: el amarillo de la pausa y el ámbar de la alerta tampoco se usan acá.</summary>
    private static readonly Color[] AlertColours =
    [
        Color.FromRgb(0xFF, 0xB9, 0x00),
        Color.FromRgb(0x9D, 0x5D, 0x00),
        Color.FromRgb(0xFF, 0xF3, 0xCD),
    ];

    [Fact]
    public async Task A_card_with_every_value_filled_and_valid_gets_the_soft_green_glow()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        await FillSharePointAsync(context);

        Assert.True(context.Settings.SharePoint.IsComplete);

        Glow? glow = GlowOf(context, context.Settings.SharePoint);

        Assert.NotNull(glow);
        Assert.Equal(ExpectedGlowColor, glow.Value.Color);
        Assert.Equal(ExpectedGlowOpacity, glow.Value.Opacity, 3);

        // Un halo y no una sombra: no se desplaza y se difumina sobre el borde de la tarjeta.
        Assert.Equal(0d, glow.Value.ShadowDepth);
        Assert.True(glow.Value.BlurRadius > 0, "el brillo tiene que estar difuminado.");
    }

    [Fact]
    public async Task An_empty_card_gets_no_glow()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        Assert.False(context.Settings.SharePoint.IsComplete);
        Assert.Null(GlowOf(context, context.Settings.SharePoint));
    }

    [Fact]
    public async Task A_half_filled_card_gets_no_glow()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        context.Settings.SharePoint.TenantId.Value = "tenant-de-prueba";
        await context.Settings.SharePoint.TenantId.PendingValidation;

        Assert.False(context.Settings.SharePoint.IsComplete);
        Assert.Null(GlowOf(context, context.Settings.SharePoint));
    }

    /// <summary>
    /// A101 r11: el verde del borde completo no es el del avance ni el de una alerta. El brillo es más tenue
    /// que el amarillo de la pausa y que el ámbar de la alerta, así que nunca se lee como advertencia.
    /// </summary>
    [Fact]
    public async Task The_glow_green_is_neither_the_progress_green_nor_an_alert_colour()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        await FillSharePointAsync(context);

        Glow? glow = GlowOf(context, context.Settings.SharePoint);

        Assert.NotNull(glow);
        Assert.DoesNotContain(glow.Value.Color, ProgressGreens);
        Assert.DoesNotContain(glow.Value.Color, AlertColours);
        Assert.InRange(glow.Value.Opacity, 0.2, 0.5);
    }

    /// <summary>
    /// A101 r10: la tarjeta de lectura pide las dos rutas <em>y</em> las dos hojas, así que con las rutas
    /// válidas y una sola hoja elegida todavía no está completa.
    /// </summary>
    [Fact]
    public async Task The_reading_card_is_complete_only_with_its_two_routes_and_its_two_sheets()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        context.Settings.Fill.ConsolidadoFile.Value = context.ConsolidadoInputFile;
        context.Settings.Fill.PlanillaFile.Value = context.PlanillaInputFile;
        await context.Settings.Fill.ConsolidadoFile.PendingValidation;
        await context.Settings.Fill.PlanillaFile.PendingValidation;
        await context.Settings.Fill.PendingSheetReload;

        // Las hojas se eligen y se leen en el mismo hilo que la tarjeta, como al desplegar el desplegable.
        RunOnUiThread(() =>
        {
            SettingsView view = CreateView(context);
            Wpf.Ui.Controls.Card card = CardOf(view, context.Settings.Fill);

            context.Settings.Fill.ConsolidatedSheet = "AGOSTO 2026";

            Assert.False(context.Settings.Fill.IsComplete);
            Assert.Null(card.Effect);

            context.Settings.Fill.PlanillaSheet = "AGOSTO 2026";

            Assert.True(context.Settings.Fill.IsComplete);
            Assert.NotNull(card.Effect);
        });
    }

    private static async Task FillSharePointAsync(ConfigurationTestContext context)
    {
        context.Settings.SharePoint.TenantId.Value = "tenant-de-prueba";
        context.Settings.SharePoint.ClientId.Value = "cliente-de-prueba";

        await context.Settings.SharePoint.TenantId.PendingValidation;
        await context.Settings.SharePoint.ClientId.PendingValidation;
    }

    /// <summary>
    /// El efecto resuelto en la tarjeta de la sección, leído dentro del hilo que es dueño de la ventana; nulo
    /// cuando la tarjeta no brilla.
    /// </summary>
    private static Glow? GlowOf(ConfigurationTestContext context, SettingsSectionViewModel section)
    {
        Glow? glow = null;

        RunOnUiThread(() =>
        {
            SettingsView view = CreateView(context);

            Wpf.Ui.Controls.Card card = FindVisualChildren<Wpf.Ui.Controls.Card>(view)
                .First(candidate => ShowsHeaderOf(candidate, section));

            if (card.Effect is DropShadowEffect effect)
            {
                glow = new Glow(effect.Color, effect.Opacity, effect.BlurRadius, effect.ShadowDepth);
            }
        });

        return glow;
    }

    /// <summary>Los valores del brillo resueltos en la pantalla.</summary>
    private readonly record struct Glow(Color Color, double Opacity, double BlurRadius, double ShadowDepth);

    private static bool ShowsHeaderOf(DependencyObject card, SettingsSectionViewModel section) =>
        FindVisualChildren<TextBlock>(card).Any(label => ReferenceEquals(label.DataContext, section));

    /// <summary>La tarjeta que muestra la sección, buscada en el árbol ya medido.</summary>
    private static Wpf.Ui.Controls.Card CardOf(SettingsView view, SettingsSectionViewModel section) =>
        FindVisualChildren<Wpf.Ui.Controls.Card>(view).First(candidate => ShowsHeaderOf(candidate, section));

    private static SettingsView CreateView(ConfigurationTestContext context)
    {
        SettingsView view = new() { DataContext = context.Settings, Width = 1180, Height = 760 };
        view.Measure(new Size(1180, 760));
        view.Arrange(new Rect(0, 0, 1180, 760));
        view.UpdateLayout();

        return view;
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

    /// <summary>Ejecuta el cuerpo en un hilo STA, como hace WPF al mostrar la sección.</summary>
    private static void RunOnUiThread(Action body)
    {
        Exception? failure = null;

        Thread thread = new(() =>
        {
            try
            {
                body();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "El hilo de interfaz no terminó a tiempo.");

        if (failure is not null)
        {
            throw failure;
        }
    }
}
