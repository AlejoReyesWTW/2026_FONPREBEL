using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Fonprebel.Tests;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using FonPrebel.Presentation.Views.Shared;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;
using Xunit;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// A96: las barras de los tres paneles de Logs se miden donde de verdad se dibujan —el <see cref="ScrollBar"/>
/// que la plantilla del <see cref="TextBox"/> crea— no en la propiedad que las pide. Vertical y horizontal
/// quedan visibles y con un ancho utilizable, con el tema de WPF-UI cargado igual que en la aplicación.
/// </summary>
/// <remarks>
/// El informe de la corrida es el otro usuario del control compartido: conserva el comportamiento automático
/// porque su texto se ajusta y no tiene líneas largas que recorrer.
/// </remarks>
public sealed class LogsScrollBarVisibilityTests
{
    /// <summary>Ancho o alto mínimo para que la barra se pueda arrastrar con el mouse.</summary>
    private const double UsableBarSize = 12d;

    private static readonly string[] PanelNames =
    [
        "ExecutionLogBox",
        "ErrorLogBox",
        "InconsistencyLogBox",
    ];

    [Fact]
    public async Task The_three_log_panels_draw_a_real_visible_vertical_and_horizontal_scroll_bar()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        string longLine = new('x', 400);

        string logFolder = Path.GetDirectoryName(paths.ExecutionLogPath(today))!;
        Directory.CreateDirectory(logFolder);
        string[] manyLongLines = Enumerable
            .Range(0, 60)
            .Select(index => $"{DateTime.Now:HH:mm:ss} INFORME línea {index} {longLine}")
            .ToArray();

        File.WriteAllLines(paths.ExecutionLogPath(today), manyLongLines);
        File.WriteAllLines(paths.ErrorLogPath(today), manyLongLines);
        File.WriteAllLines(paths.InconsistencyLogPath(today), manyLongLines);

        LogsViewModel viewModel = new(paths);
        await viewModel.RefreshCommand.ExecuteAsync(null);

        StaTest.Run(() =>
        {
            LogsView view = new() { DataContext = viewModel };

            // El tema de WPF-UI, como lo carga App.xaml: sus estilos implícitos son los que pueden tapar la barra.
            view.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Light });
            view.Resources.MergedDictionaries.Add(new ControlsDictionary());

            VisualTreeSearch.Realize(view);

            foreach (string name in PanelNames)
            {
                CopyableTextView panel = Assert.IsType<CopyableTextView>(view.FindName(name));
                TextBox box = Assert.Single(VisualTreeSearch.Find<TextBox>(panel));

                ScrollBar vertical = Assert.Single(
                    VisualTreeSearch.Find<ScrollBar>(box),
                    bar => bar.Orientation == Orientation.Vertical);

                ScrollBar horizontal = Assert.Single(
                    VisualTreeSearch.Find<ScrollBar>(box),
                    bar => bar.Orientation == Orientation.Horizontal);

                // El mensaje lleva la medición real: es lo que se reporta y sirve para ver el antes y el después.
                string measured =
                    $"{name}: vertical pedida = {box.VerticalScrollBarVisibility}, " +
                    $"horizontal pedida = {box.HorizontalScrollBarVisibility}; " +
                    $"barra vertical = {vertical.Visibility} / {vertical.ActualWidth:0.#} px, " +
                    $"barra horizontal = {horizontal.Visibility} / {horizontal.ActualHeight:0.#} px.";

                Assert.True(box.VerticalScrollBarVisibility == ScrollBarVisibility.Visible, measured);
                Assert.True(box.HorizontalScrollBarVisibility == ScrollBarVisibility.Visible, measured);
                Assert.True(vertical.Visibility == Visibility.Visible, measured);
                Assert.True(vertical.ActualWidth >= UsableBarSize, measured);
                Assert.True(horizontal.Visibility == Visibility.Visible, measured);
                Assert.True(horizontal.ActualHeight >= UsableBarSize, measured);
            }
        });
    }

    [Fact]
    public void The_execution_report_keeps_the_automatic_behaviour_of_the_shared_control()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel viewModel = new(new ConfigurationReadinessGate())
            {
                HasRunReport = true,
                RunReportText = "BASE: 3 filas." + Environment.NewLine + "PLANILLA: 2 filas.",
            };

            ExecutionView view = new() { DataContext = viewModel };
            VisualTreeSearch.Realize(view);

            CopyableTextView report = Assert.IsType<CopyableTextView>(view.FindName("RunReportView"));
            TextBox box = Assert.Single(VisualTreeSearch.Find<TextBox>(report));

            // El informe sigue con las barras automáticas: no se le impuso la visibilidad fija de los logs.
            Assert.Equal(ScrollBarVisibility.Auto, box.VerticalScrollBarVisibility);
            Assert.Equal(ScrollBarVisibility.Disabled, box.HorizontalScrollBarVisibility);
        });
    }
}
