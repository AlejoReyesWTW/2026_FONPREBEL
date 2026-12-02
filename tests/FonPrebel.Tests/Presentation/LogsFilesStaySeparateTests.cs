using System.IO;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// §2.29 (spec 0.29, regla 1): cada bitácora muestra sólo lo suyo. Lo de ejecución en ejecución, lo de errores en
/// errores y lo de inconsistencias en inconsistencias; nada se mezcla entre paneles.
/// </summary>
public sealed class LogsFilesStaySeparateTests
{
    [Fact]
    public async Task Each_panel_shows_only_the_lines_of_its_own_file()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);

        await File.WriteAllLinesAsync(paths.ExecutionLogPath(today), ["sólo ejecución uno", "sólo ejecución dos"]);
        await File.WriteAllLinesAsync(paths.ErrorLogPath(today), ["sólo errores"]);
        await File.WriteAllLinesAsync(paths.InconsistencyLogPath(today), ["sólo inconsistencias"]);

        LogsViewModel viewModel = new(paths);
        await RefreshAsync(viewModel);

        Assert.Equal(string.Join(Environment.NewLine, "sólo ejecución uno", "sólo ejecución dos"), viewModel.ExecutionLogText);
        Assert.Equal("sólo errores", viewModel.ErrorLogText);
        Assert.Equal("sólo inconsistencias", viewModel.InconsistencyLogText);

        Assert.DoesNotContain("sólo errores", viewModel.ExecutionLogText, StringComparison.Ordinal);
        Assert.DoesNotContain("sólo inconsistencias", viewModel.ExecutionLogText, StringComparison.Ordinal);
        Assert.DoesNotContain("sólo ejecución", viewModel.ErrorLogText, StringComparison.Ordinal);
        Assert.DoesNotContain("sólo inconsistencias", viewModel.ErrorLogText, StringComparison.Ordinal);
        Assert.DoesNotContain("sólo ejecución", viewModel.InconsistencyLogText, StringComparison.Ordinal);
        Assert.DoesNotContain("sólo errores", viewModel.InconsistencyLogText, StringComparison.Ordinal);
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
}
