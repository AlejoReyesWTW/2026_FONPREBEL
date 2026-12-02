using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using FonPrebel.Presentation.Views.Shared;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S57 (A67) y §2.29 (spec 0.30, regla 1): la pantalla Logs muestra las tres bitácoras del día —
/// <c>ejecucion.log</c>, <c>errores.log</c> e <c>inconsistencias.log</c>— con el mismo aspecto y el mismo
/// comportamiento: un panel por bitácora, el contador de líneas de cada una, el selector de día aplicado a las tres
/// y el texto copiable de siempre.
/// </summary>
/// <remarks>
/// La sección dispara su lectura sola al abrirse y al cambiar el día, así que cada prueba espera a que esa
/// lectura termine antes de leer el resultado: sin esa espera la comprobación dependería de los tiempos.
/// </remarks>
public sealed class LogsThreePanelsTests
{
    private const string InconsistencyLine =
        "PLANILLA «AGOSTO 2026» fila 131 (cédula 32704601, póliza 195890269, 2 filas): no se completó — la póliza " +
        "no existe en la BASE «AGOSTO». Se dejó el bloque sin modificar.";

    [Fact]
    public async Task The_three_logs_of_the_day_are_read_in_their_own_panel()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);

        await File.WriteAllLinesAsync(paths.ExecutionLogPath(today), ["uno", "dos"]);
        await File.WriteAllLinesAsync(paths.ErrorLogPath(today), ["falla de la aplicación"]);
        await File.WriteAllLinesAsync(paths.InconsistencyLogPath(today), [InconsistencyLine]);

        LogsViewModel viewModel = new(paths);
        await RefreshAsync(viewModel);

        Assert.Equal(2, viewModel.ExecutionLineCount);
        Assert.Equal(1, viewModel.ErrorLineCount);
        Assert.Equal(1, viewModel.InconsistencyLineCount);
        Assert.Equal(InconsistencyLine, viewModel.InconsistencyLogText);
        Assert.False(viewModel.IsEmpty);
    }

    /// <summary>El selector de día es uno solo y vale para los tres paneles.</summary>
    [Fact]
    public async Task The_day_selector_applies_to_the_three_logs()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        DateOnly yesterday = today.AddDays(-1);

        await File.WriteAllLinesAsync(paths.ExecutionLogPath(today), ["ejecución de hoy"]);
        await File.WriteAllLinesAsync(paths.ErrorLogPath(today), ["error de hoy"]);
        await File.WriteAllLinesAsync(paths.InconsistencyLogPath(today), ["incongruencia de hoy"]);

        await File.WriteAllLinesAsync(paths.ExecutionLogPath(yesterday), ["ejecución de ayer"]);
        await File.WriteAllLinesAsync(paths.ErrorLogPath(yesterday), ["error de ayer"]);
        await File.WriteAllLinesAsync(paths.InconsistencyLogPath(yesterday), ["incongruencia de ayer"]);

        LogsViewModel viewModel = new(paths);
        await RefreshAsync(viewModel);

        viewModel.SelectedDay = yesterday;
        await RefreshAsync(viewModel);

        Assert.Equal("ejecución de ayer", viewModel.ExecutionLogText);
        Assert.Equal("error de ayer", viewModel.ErrorLogText);
        Assert.Equal("incongruencia de ayer", viewModel.InconsistencyLogText);
        Assert.Equal(1, viewModel.ExecutionLineCount);
        Assert.Equal(1, viewModel.ErrorLineCount);
        Assert.Equal(1, viewModel.InconsistencyLineCount);
    }

    /// <summary>Sin actividad, las tres bitácoras vacías dejan el aviso de estado vacío.</summary>
    [Fact]
    public async Task A_day_without_the_three_logs_is_empty()
    {
        using TempDirectory temp = new();
        LogsViewModel viewModel = new(new AppPaths(temp.Path));

        await RefreshAsync(viewModel);

        Assert.True(viewModel.IsEmpty);
        Assert.Equal(0, viewModel.ExecutionLineCount);
        Assert.Equal(0, viewModel.ErrorLineCount);
        Assert.Equal(0, viewModel.InconsistencyLineCount);
        Assert.Equal(string.Empty, viewModel.InconsistencyLogText);
    }

    /// <summary>
    /// S57: tres paneles con el mismo control copiable y la tercera caja recibe el texto de las incongruencias.
    /// </summary>
    [Fact]
    public async Task The_view_shows_three_panels_and_the_third_one_gets_the_inconsistencies()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);

        await File.WriteAllLinesAsync(paths.ExecutionLogPath(today), ["ejecución del día"]);
        await File.WriteAllLinesAsync(paths.ErrorLogPath(today), ["error del día"]);
        await File.WriteAllLinesAsync(paths.InconsistencyLogPath(today), [InconsistencyLine]);

        LogsViewModel viewModel = new(paths);
        await RefreshAsync(viewModel);

        StaTest.Run(() =>
        {
            LogsView view = new() { DataContext = viewModel };

            view.Measure(new Size(1180, 760));
            view.Arrange(new Rect(0, 0, 1180, 760));
            view.UpdateLayout();

            Assert.Equal(3, Children<CopyableTextView>(view).Count());

            CopyableTextView inconsistencies =
                Assert.IsType<CopyableTextView>(view.FindName("InconsistencyLogBox"));

            Assert.Equal(
                nameof(LogsViewModel.InconsistencyLogText),
                BindingOperations.GetBinding(inconsistencies, CopyableTextView.TextProperty)?.Path.Path);
            Assert.Contains("fila 131", inconsistencies.Text, StringComparison.Ordinal);
            Assert.True(inconsistencies.IsMonospaced);

            // El panel se anuncia con el nombre del archivo que muestra.
            TextBlock[] titles = Children<TextBlock>(view)
                .Where(title => title.Text.EndsWith(".log", StringComparison.Ordinal))
                .ToArray();

            Assert.Contains(titles, title => title.Text == "ejecucion.log");
            Assert.Contains(titles, title => title.Text == "errores.log");
            Assert.Contains(titles, title => title.Text == "inconsistencias.log");
        });
    }

    /// <summary>
    /// Deja los paneles con lo último leído: espera a que termine la lectura que la sección dispara sola y pide
    /// una lectura más del día elegido, que es la que la prueba necesita observar.
    /// </summary>
    private static async Task RefreshAsync(LogsViewModel viewModel)
    {
        await WaitUntilIdleAsync(viewModel);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        await WaitUntilIdleAsync(viewModel);
    }

    private static async Task WaitUntilIdleAsync(LogsViewModel viewModel)
    {
        for (int attempt = 0; attempt < 500 && viewModel.RefreshCommand.IsRunning; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.False(viewModel.RefreshCommand.IsRunning, "La lectura de las bitácoras no terminó a tiempo.");
    }

    private static IEnumerable<T> Children<T>(DependencyObject parent)
        where T : DependencyObject
    {
        foreach (object? child in System.Windows.LogicalTreeHelper.GetChildren(parent))
        {
            if (child is not DependencyObject node)
            {
                continue;
            }

            if (node is T match)
            {
                yield return match;
            }

            foreach (T nested in Children<T>(node))
            {
                yield return nested;
            }
        }
    }
}
