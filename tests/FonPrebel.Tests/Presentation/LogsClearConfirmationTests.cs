using System.IO;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Configuration;
using Xunit;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// §2.29 (spec 0.30, regla 4): vaciar una bitácora pide confirmación y el modal dice cuántas líneas se van a
/// perder. Cerrar el modal sin confirmar no toca el archivo.
/// </summary>
/// <remarks>
/// Se mira el archivo real del día, no el texto del panel: lo que se comprueba es que el contenido sigue en disco.
/// El conteo del modal se lee del archivo completo, así que una bitácora más larga que lo que muestra el panel
/// informa lo que de verdad se pierde.
/// </remarks>
public sealed class LogsClearConfirmationTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public async Task A_declined_confirmation_leaves_the_file_exactly_as_it_was()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        string[] lines = ["línea uno", "línea dos", "línea tres", "línea cuatro", "línea cinco"];

        await File.WriteAllLinesAsync(paths.ExecutionLogPath(Today), lines);

        FonPrebelLogging.CreateConfiguration(paths, out ILogFileWriter writer);

        FakeConfirmationDialog dialog = new() { Response = false };
        LogsViewModel viewModel = new(paths, writer, dialog);
        await RefreshAsync(viewModel);

        Assert.Equal(5, viewModel.ExecutionLineCount);

        await viewModel.ClearExecutionCommand.ExecuteAsync(null);
        await RefreshAsync(viewModel);

        // El analista dijo que no: el archivo queda igual, línea por línea, y el panel sigue mostrando su contenido.
        Assert.Equal(1, dialog.RequestCount);
        Assert.Equal(lines, await File.ReadAllLinesAsync(paths.ExecutionLogPath(Today)));
        Assert.Equal(5, viewModel.ExecutionLineCount);
        Assert.False(string.IsNullOrEmpty(viewModel.ExecutionLogText));
    }

    [Fact]
    public async Task The_confirmation_says_how_many_lines_are_lost_and_a_confirmed_clear_empties_the_file()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        string[] lines = [.. Enumerable.Range(1, 12).Select(index => $"línea {index}")];

        await File.WriteAllLinesAsync(paths.ExecutionLogPath(Today), lines);

        FonPrebelLogging.CreateConfiguration(paths, out ILogFileWriter writer);

        FakeConfirmationDialog dialog = new() { Response = true };
        LogsViewModel viewModel = new(paths, writer, dialog);
        await RefreshAsync(viewModel);

        await viewModel.ClearExecutionCommand.ExecuteAsync(null);
        await RefreshAsync(viewModel);

        Assert.Equal(1, dialog.RequestCount);
        Assert.Contains("12", dialog.LastMessage, StringComparison.Ordinal);
        Assert.Contains("líneas", dialog.LastMessage, StringComparison.Ordinal);
        Assert.Contains("ejecucion.log", dialog.LastMessage, StringComparison.Ordinal);

        Assert.Empty(await File.ReadAllLinesAsync(paths.ExecutionLogPath(Today)));
        Assert.Equal(0, viewModel.ExecutionLineCount);
    }

    /// <summary>
    /// El panel muestra la cola de la bitácora, pero el modal cuenta el archivo completo: lo que se va a perder es
    /// el día entero, no las líneas que alcanzan a verse en la pantalla.
    /// </summary>
    [Fact]
    public async Task The_confirmation_counts_the_whole_file_and_not_only_the_lines_the_panel_shows()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        int total = LogsViewModel.MaximumLinesPerLog + 47;

        await File.WriteAllLinesAsync(
            paths.InconsistencyLogPath(Today),
            [.. Enumerable.Range(1, total).Select(index => $"incongruencia {index}")]);

        FonPrebelLogging.CreateConfiguration(paths, out ILogFileWriter writer);

        FakeConfirmationDialog dialog = new() { Response = false };
        LogsViewModel viewModel = new(paths, writer, dialog);
        await RefreshAsync(viewModel);

        Assert.Equal(LogsViewModel.MaximumLinesPerLog, viewModel.InconsistencyLineCount);

        await viewModel.ClearInconsistencyCommand.ExecuteAsync(null);

        Assert.Contains(total.ToString(), dialog.LastMessage, StringComparison.Ordinal);
        Assert.Equal(total, (await File.ReadAllLinesAsync(paths.InconsistencyLogPath(Today))).Length);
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
