using System.IO;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels;
using Serilog;
using Serilog.Core;
using Xunit;

namespace FonPrebel.Tests.Logging;

/// <summary>
/// §2.29 (spec 0.30, regla 1): los tres archivos se llaman en español —<c>ejecucion.log</c>, <c>errores.log</c> e
/// <c>inconsistencias.log</c>— y los días anteriores conservan el nombre con el que se escribieron: cambiar el
/// nombre no renombra el pasado, no lo borra y no deja el panel vacío para un día que sí tiene su bitácora.
/// </summary>
/// <remarks>
/// Todo se afirma sobre los archivos reales en disco: se escribe con el logger de la aplicación y se lee con el
/// mismo lector de la pantalla Logs, la misma ruta que usa el analista.
/// </remarks>
[Collection(LogCollection.Name)]
public sealed class LogFileNamesTests : IDisposable
{
    private const string LegacyExecution = "execution.log";
    private const string LegacyErrors = "errors.log";

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;
    private readonly Logger _logger;

    public LogFileNamesTests()
    {
        _paths = new AppPaths(_temp.Path);
        _logger = FonPrebelLogging.CreateConfiguration(_paths, out _).CreateLogger();
    }

    public void Dispose()
    {
        _logger.Dispose();
        _temp.Dispose();
    }

    /// <summary>
    /// Regla 1: los tres archivos del día se escriben con el nombre en español, y ninguna de las dos bitácoras que
    /// cambiaron de nombre aparece con el nombre anterior.
    /// </summary>
    [Fact]
    public void The_three_logs_of_the_day_are_written_with_the_spanish_names()
    {
        _logger.Information("ejecución del día");
        _logger.Error("error del día");
        InconsistencyLog.Write(_logger, "incongruencia del día");

        string folder = Path.GetDirectoryName(_paths.ExecutionLogPath(Today))!;

        Assert.True(File.Exists(Path.Combine(folder, "ejecucion.log")), "Falta ejecucion.log del día.");
        Assert.True(File.Exists(Path.Combine(folder, "errores.log")), "Falta errores.log del día.");
        Assert.True(File.Exists(Path.Combine(folder, "inconsistencias.log")), "Falta inconsistencias.log del día.");

        Assert.False(
            File.Exists(Path.Combine(folder, LegacyExecution)),
            "El día nuevo no puede quedar escrito con el nombre anterior.");
        Assert.False(
            File.Exists(Path.Combine(folder, LegacyErrors)),
            "El día nuevo no puede quedar escrito con el nombre anterior.");

        Assert.Single(LogFileReader.ReadLastLines(Path.Combine(folder, "inconsistencias.log"), 10));
    }

    /// <summary>
    /// Regla 1: un día que se escribió antes del cambio de nombre se sigue leyendo desde la pantalla, y el archivo
    /// anterior queda donde estaba con su contenido intacto: no se renombra ni se borra nada.
    /// </summary>
    [Fact]
    public async Task A_day_written_with_the_old_names_is_still_read_and_the_files_are_not_moved()
    {
        DateOnly oldDay = Today.AddDays(-3);
        // S159 (spec 0.57, regla 2): el día ya escrito vive en la carpeta antigua, Logs\AAAA-MM-DD\.
        string folder = _paths.LogsLegacyDayDirectory(oldDay);
        Directory.CreateDirectory(folder);
        string oldExecution = Path.Combine(folder, LegacyExecution);
        string oldErrors = Path.Combine(folder, LegacyErrors);

        await File.WriteAllLinesAsync(oldExecution, ["ejecución de ese día", "otra línea"]);
        await File.WriteAllLinesAsync(oldErrors, ["error de ese día"]);

        LogsViewModel viewModel = new(_paths);
        await RefreshAsync(viewModel);
        viewModel.SelectedDay = oldDay;
        await RefreshAsync(viewModel);

        Assert.Equal(2, viewModel.ExecutionLineCount);
        Assert.Equal(1, viewModel.ErrorLineCount);
        Assert.Contains("ejecución de ese día", viewModel.ExecutionLogText, StringComparison.Ordinal);
        Assert.Contains("error de ese día", viewModel.ErrorLogText, StringComparison.Ordinal);
        Assert.False(viewModel.IsEmpty, "El día tiene su bitácora anterior: el panel no puede quedar vacío.");

        // Nada se movió ni se borró: los dos archivos anteriores siguen con su contenido, y el nombre nuevo no
        // apareció para ese día.
        Assert.Equal(2, (await File.ReadAllLinesAsync(oldExecution)).Length);
        Assert.Single(await File.ReadAllLinesAsync(oldErrors));
        Assert.False(File.Exists(Path.Combine(folder, "ejecucion.log")));
        Assert.False(File.Exists(Path.Combine(folder, "errores.log")));
    }

    /// <summary>
    /// Regla 1: un día con el nombre anterior se puede seguir vaciando desde su panel; el vaciado deja en cero el
    /// archivo anterior, sin crear uno nuevo con el nombre en español.
    /// </summary>
    [Fact]
    public async Task A_day_with_the_old_names_can_still_be_cleared_from_its_panel()
    {
        DateOnly oldDay = Today.AddDays(-2);
        string folder = _paths.LogsLegacyDayDirectory(oldDay);
        Directory.CreateDirectory(folder);
        string oldExecution = Path.Combine(folder, LegacyExecution);

        await File.WriteAllLinesAsync(oldExecution, ["línea uno", "línea dos", "línea tres"]);

        FonPrebelLogging.CreateConfiguration(_paths, out ILogFileWriter writer);

        LogsViewModel viewModel = new(_paths, writer);
        await RefreshAsync(viewModel);
        viewModel.SelectedDay = oldDay;
        await RefreshAsync(viewModel);

        Assert.Equal(3, viewModel.ExecutionLineCount);

        await viewModel.ClearExecutionCommand.ExecuteAsync(null);
        await RefreshAsync(viewModel);

        Assert.Equal(0, viewModel.ExecutionLineCount);
        Assert.Empty(await File.ReadAllLinesAsync(oldExecution));
        Assert.False(File.Exists(Path.Combine(folder, "ejecucion.log")));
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
