using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Presentation;
using UiButton = Wpf.Ui.Controls.Button;

namespace FonPrebel.Tests.Logging;

/// <summary>
/// S160 (spec 0.57, «La pantalla de Logs deja elegir el día»): con el selector de fecha la pantalla carga los tres
/// logs del día elegido —ejecución, errores e incongruencias— o dice «No hay logs para cargar» cuando ese día no
/// tiene ninguno; arriba hay un botón azul «Volver a los logs de hoy» que devuelve la pantalla al día en curso y el
/// refresco automático sigue actualizando el día elegido.
/// </summary>
/// <remarks>
/// Todo se afirma sobre los archivos reales de un directorio temporal y sobre la vista armada en un hilo STA: el
/// selector de fecha y el botón son controles de la pantalla, no sólo propiedades del ViewModel.
/// </remarks>
[Collection(LogCollection.Name)]
public sealed class LogsDaySelectionTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    /// <summary>El texto exacto que el analista ve cuando el día elegido no tiene logs.</summary>
    private const string NoLogsText = "No hay logs para cargar";

    [Fact]
    public async Task Choosing_a_day_with_logs_loads_the_three_logs_of_that_day()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        DateOnly yesterday = Today.AddDays(-1);

        await File.WriteAllLinesAsync(paths.ExecutionLogPath(Today), ["ejecución de hoy"]);
        await File.WriteAllLinesAsync(paths.ExecutionLogPath(yesterday), ["ejecución de ayer", "otra de ayer"]);
        await File.WriteAllLinesAsync(paths.ErrorLogPath(yesterday), ["error de ayer"]);
        await File.WriteAllLinesAsync(paths.InconsistencyLogPath(yesterday), ["incongruencia de ayer"]);

        LogsViewModel viewModel = new(paths);
        await RefreshAsync(viewModel);
        Assert.Equal(1, viewModel.ExecutionLineCount);

        // El selector de fecha entrega un DateTime: es el camino de la pantalla, no el del día ya armado.
        viewModel.SelectedDate = yesterday.ToDateTime(TimeOnly.MinValue);
        await RefreshAsync(viewModel);

        Assert.Equal(2, viewModel.ExecutionLineCount);
        Assert.Equal(1, viewModel.ErrorLineCount);
        Assert.Equal(1, viewModel.InconsistencyLineCount);
        Assert.Contains("ejecución de ayer", viewModel.ExecutionLogText, StringComparison.Ordinal);
        Assert.Equal("error de ayer", viewModel.ErrorLogText);
        Assert.Equal("incongruencia de ayer", viewModel.InconsistencyLogText);
        Assert.False(viewModel.IsEmpty);
    }

    /// <summary>
    /// S160: un día sin bitácoras deja la pantalla diciendo que no hay logs para cargar, con ese texto a la vista y
    /// no escondido.
    /// </summary>
    [Fact]
    public async Task Choosing_a_day_without_logs_shows_there_are_no_logs_to_load()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);

        await File.WriteAllLinesAsync(paths.ExecutionLogPath(Today), ["ejecución de hoy"]);

        LogsViewModel viewModel = new(paths);
        await RefreshAsync(viewModel);

        viewModel.SelectedDate = Today.AddDays(-5).ToDateTime(TimeOnly.MinValue);
        await RefreshAsync(viewModel);

        Assert.True(viewModel.IsEmpty);
        Assert.Equal(0, viewModel.ExecutionLineCount);

        StaTest.Run(() =>
        {
            LogsView view = new() { DataContext = viewModel };
            VisualTreeSearch.Realize(view);

            TextBlock message = Assert.Single(Children<TextBlock>(view), block => block.Text == NoLogsText);

            Assert.Equal(Visibility.Visible, message.Visibility);
        });
    }

    /// <summary>Estando en otro día, el botón devuelve la pantalla a los logs del día de hoy.</summary>
    [Fact]
    public async Task Back_to_today_returns_the_panel_to_the_logs_of_today()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        DateOnly yesterday = Today.AddDays(-1);

        await File.WriteAllLinesAsync(paths.ExecutionLogPath(Today), ["ejecución de hoy"]);
        await File.WriteAllLinesAsync(paths.ExecutionLogPath(yesterday), ["ejecución de ayer"]);

        LogsViewModel viewModel = new(paths);
        await RefreshAsync(viewModel);

        viewModel.SelectedDate = yesterday.ToDateTime(TimeOnly.MinValue);
        await RefreshAsync(viewModel);
        Assert.Equal("ejecución de ayer", viewModel.ExecutionLogText);

        viewModel.GoToTodayCommand.Execute(null);
        await RefreshAsync(viewModel);

        Assert.Equal(Today, viewModel.SelectedDay);
        Assert.Equal(Today.ToDateTime(TimeOnly.MinValue), viewModel.SelectedDate);
        Assert.Equal("ejecución de hoy", viewModel.ExecutionLogText);
        Assert.Equal(1, viewModel.ExecutionLineCount);
    }

    /// <summary>
    /// S160: el refresco automático sigue latiendo para el día elegido: lo que se escribe en ese día aparece solo y
    /// lo del día de hoy no se cuela en los paneles.
    /// </summary>
    [Fact]
    public async Task The_automatic_refresh_keeps_updating_the_selected_day()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        DateOnly yesterday = Today.AddDays(-1);

        await File.WriteAllLinesAsync(paths.ExecutionLogPath(yesterday), ["primera de ayer"]);

        LogsViewModel viewModel = new(paths);
        viewModel.RefreshInterval = TimeSpan.FromMilliseconds(40);
        await RefreshAsync(viewModel);

        viewModel.SelectedDate = yesterday.ToDateTime(TimeOnly.MinValue);
        await RefreshAsync(viewModel);
        Assert.Equal(1, viewModel.ExecutionLineCount);

        viewModel.Activate();
        await WaitUntilIdleAsync(viewModel);

        await File.AppendAllTextAsync(
            paths.ExecutionLogPath(yesterday),
            "segunda de ayer" + Environment.NewLine);

        await WaitUntilAsync(() => viewModel.ExecutionLineCount == 2, 4000);

        Assert.Contains("segunda de ayer", viewModel.ExecutionLogText, StringComparison.Ordinal);

        viewModel.Deactivate();

        await File.WriteAllLinesAsync(paths.ExecutionLogPath(Today), ["sólo de hoy"]);
        await RefreshAsync(viewModel);

        Assert.Equal(2, viewModel.ExecutionLineCount);
        Assert.DoesNotContain("sólo de hoy", viewModel.ExecutionLogText, StringComparison.Ordinal);
    }

    /// <summary>
    /// S160: la pantalla tiene dos controles nuevos arriba —el selector de fecha enlazado al día elegido y el botón
    /// azul «Volver a los logs de hoy» enlazado a su comando—, con el azul del diseño y no el del acento de Windows.
    /// </summary>
    [Fact]
    public void The_view_has_a_date_selector_and_the_blue_back_to_today_button()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        LogsViewModel viewModel = new(paths);

        StaTest.Run(() =>
        {
            LogsView view = new() { DataContext = viewModel };
            VisualTreeSearch.Realize(view);

            DatePicker picker = Assert.IsType<DatePicker>(view.FindName("DayPicker"));
            Assert.Equal(
                nameof(LogsViewModel.SelectedDate),
                BindingOperations.GetBinding(picker, DatePicker.SelectedDateProperty)?.Path.Path);

            UiButton button = Assert.IsType<UiButton>(view.FindName("BackToTodayButton"));
            Assert.Equal("Volver a los logs de hoy", button.Content);
            Assert.Equal(
                nameof(LogsViewModel.GoToTodayCommand),
                BindingOperations.GetBinding(button, ButtonBase.CommandProperty)?.Path?.Path);

            Border surface = Assert.IsType<Border>(button.Template.FindName("Surface", button));

            Assert.Equal(
                Color.FromRgb(0x00, 0x78, 0xD4),
                Assert.IsType<SolidColorBrush>(surface.Background).Color);
        });
    }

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

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMilliseconds)
    {
        for (int elapsed = 0; elapsed < timeoutMilliseconds; elapsed += 20)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.True(condition(), $"La condición no se cumplió dentro de {timeoutMilliseconds} ms.");
    }

    private static IEnumerable<T> Children<T>(DependencyObject parent)
        where T : DependencyObject
    {
        foreach (object? child in LogicalTreeHelper.GetChildren(parent))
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
