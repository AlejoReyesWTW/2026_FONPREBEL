using System.IO;
using System.Windows;
using System.Windows.Controls;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using FonPrebel.Presentation.Views.Shared;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// A62: la pantalla que mostraba texto que no se podía seleccionar —Logs— usa el control compartido en lugar de
/// su propio marcado. El mini-log de Conexiones se comprueba en <c>ConnectionMiniLogCopyTests</c>.
/// </summary>
/// <remarks>
/// §2.29 regla 1: la pantalla Ejecución ya no tiene ninguna caja de registros —el informe de la corrida se lee en
/// Logs—, así que el control compartido queda usado por las tres bitácoras y por el mini-log de Conexiones. Que
/// Ejecución no tenga ninguna caja se comprueba en <c>ExecutionScreenNoTraceTests</c>.
/// </remarks>
public sealed class CopyableTextViewUsageTests
{
    [Fact]
    public async Task The_logs_screen_shows_both_logs_in_the_shared_copyable_control()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);

        string logFolder = Path.GetDirectoryName(paths.ExecutionLogPath(today))!;
        Directory.CreateDirectory(logFolder);
        await File.WriteAllLinesAsync(paths.ExecutionLogPath(today), ["linea uno", "linea dos"]);
        await File.WriteAllLinesAsync(paths.ErrorLogPath(today), ["error uno"]);

        LogsViewModel viewModel = new(paths);
        await viewModel.RefreshCommand.ExecuteAsync(null);

        // Los contadores que ya mostraba la pantalla siguen leyéndose del ViewModel.
        Assert.Equal(2, viewModel.ExecutionLineCount);
        Assert.Equal(1, viewModel.ErrorLineCount);

        StaTest.Run(() =>
        {
            LogsView view = new() { DataContext = viewModel };

            Realize(view);

            CopyableTextView execution = Assert.IsType<CopyableTextView>(view.FindName("ExecutionLogBox"));
            CopyableTextView errors = Assert.IsType<CopyableTextView>(view.FindName("ErrorLogBox"));

            Assert.Contains("linea uno", execution.Text, StringComparison.Ordinal);
            Assert.Contains("error uno", errors.Text, StringComparison.Ordinal);
            Assert.True(execution.IsMonospaced);
            Assert.True(errors.IsMonospaced);
        });
    }

    /// <summary>
    /// Sólo queda una implementación de la copia en todo el producto: la del control compartido. Si la
    /// pantalla de Logs vuelve a tener su propio manejador, esta prueba lo dice.
    /// </summary>
    [Fact]
    public void The_logs_screen_does_not_keep_its_own_copy_code()
    {
        string[] copyMethods = typeof(LogsView)
            .GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Select(method => method.Name)
            .Where(name => name.Contains("Copy", StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(copyMethods);
    }

    [Fact]
    public void The_execution_screen_does_not_use_the_shared_copy_control_any_more()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel viewModel = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = viewModel };

            Realize(view);

            // §2.29 regla 1: la sección de registros de Ejecución se retiró completa y no se reemplazó por otra.
            Assert.Empty(VisualTreeSearch.Find<CopyableTextView>(view));
        });
    }

    private static void Realize(UserControl view)
    {
        view.Measure(new Size(1180, 760));
        view.Arrange(new Rect(0, 0, 1180, 760));
        view.UpdateLayout();
    }
}
