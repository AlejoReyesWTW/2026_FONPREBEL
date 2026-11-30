using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using FonPrebel.Presentation.Views.Shared;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// A62: las dos pantallas que mostraban texto que no se podía seleccionar —Logs y el informe de Ejecución—
/// usan el control compartido en lugar de su propio marcado. El mini-log de Conexiones se comprueba en
/// <c>ConnectionMiniLogCopyTests</c>.
/// </summary>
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
    public void The_execution_report_is_shown_in_the_shared_copyable_control()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel viewModel = new(new ConfigurationReadinessGate());
            ExecutionView view = new() { DataContext = viewModel };

            Realize(view);

            CopyableTextView report = Assert.IsType<CopyableTextView>(view.FindName("RunReportView"));

            Assert.Equal(
                nameof(ExecutionViewModel.RunReportText),
                BindingOperations.GetBinding(report, CopyableTextView.TextProperty)?.Path.Path);

            // El informe sigue ajustando el texto y conservando su alto acotado, como la caja anterior.
            Assert.Equal(TextWrapping.Wrap, report.Wrapping);
            Assert.Equal(220d, report.MaxHeight);
        });
    }

    private static void Realize(UserControl view)
    {
        view.Measure(new Size(1180, 760));
        view.Arrange(new Rect(0, 0, 1180, 760));
        view.UpdateLayout();
    }
}
