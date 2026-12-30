using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S184 (T132): la barra de progreso general de la pantalla Ejecución se pintaba con el color de acento del
/// sistema —en el equipo del analista se veía rojo/rosado— y «chillaba mucho». Queda con el verde de la marca
/// (el mismo del botón de iniciar y de la fase completada) sobre una pista verde clara, con color propio y
/// sin depender del acento del sistema.
/// </summary>
public sealed class ExecutionProgressBarColorTests
{
    /// <summary>El verde de la marca: el del botón de iniciar y el de una fase completada.</summary>
    private static readonly Color BrandGreen = Color.FromRgb(0x10, 0x7C, 0x10);

    /// <summary>La pista: el mismo verde al 15 % sobre blanco, clara y de la misma familia.</summary>
    private static readonly Color TrackGreen = Color.FromRgb(0xDB, 0xEB, 0xDB);

    [Fact]
    public void The_general_progress_bar_uses_the_brand_green_and_a_light_green_track()
    {
        StaTest.Run(() =>
        {
            ProgressBar bar = RealizeGeneralBar();

            // Los colores resueltos son los de la paleta, no los del acento del sistema.
            Assert.Equal(BrandGreen, SolidColor(bar.Foreground));
            Assert.Equal(TrackGreen, SolidColor(bar.Background));

            // Y son los que se pintan de verdad en la plantilla: relleno verde sobre pista clara.
            Assert.Equal(BrandGreen, SolidColor(IndicatorPart(bar).Background));
            Assert.Equal(TrackGreen, SolidColor(TrackPart(bar).Background));
        });
    }

    [Fact]
    public void The_general_progress_bar_keeps_measuring_the_run_progress()
    {
        StaTest.Run(() =>
        {
            ProgressBar bar = RealizeGeneralBar();

            Assert.Equal(
                "RunProgress.Percent",
                BindingOperations.GetBinding(bar, RangeBase.ValueProperty)?.Path.Path);
            Assert.Equal(100d, bar.Maximum);
            Assert.Equal(8d, bar.Height);
            Assert.Equal("Progreso general", LabelOf(bar));
        });
    }

    private static ProgressBar RealizeGeneralBar()
    {
        using ExecutionViewModel execution = new(new ConfigurationReadinessGate());
        ExecutionView view = new() { DataContext = execution };
        VisualTreeSearch.Realize(view);

        return Assert.Single(VisualTreeSearch.Find<ProgressBar>(view));
    }

    private static Border IndicatorPart(ProgressBar bar) =>
        Assert.IsType<Border>(bar.Template.FindName("PART_Indicator", bar));

    private static Border TrackPart(ProgressBar bar) =>
        Assert.IsType<Border>(bar.Template.FindName("PART_Track", bar));

    private static Color SolidColor(Brush brush) =>
        Assert.IsType<SolidColorBrush>(brush).Color;

    /// <summary>El rótulo de la tarjeta que contiene la barra, para comprobar que es la general.</summary>
    private static string? LabelOf(ProgressBar bar)
    {
        DependencyObject? current = VisualTreeHelper.GetParent(bar);

        while (current is not null)
        {
            if (current is Panel panel)
            {
                TextBlock? title = panel.Children
                    .OfType<TextBlock>()
                    .FirstOrDefault(text => text.Text == "Progreso general");

                if (title is not null)
                {
                    return title.Text;
                }
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }
}
