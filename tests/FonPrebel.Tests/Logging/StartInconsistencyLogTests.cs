using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Configuration;
using FonPrebel.Tests.Excel;
using FonPrebel.Tests.Presentation;
using Serilog;
using Xunit;

namespace FonPrebel.Tests.Logging;

/// <summary>
/// §2.29 (spec 0.30, regla 3): toda inconsistencia detectada deja su línea, también la que la pantalla avisa
/// **antes de empezar**. El analista vio la incongruencia en pantalla —la PLANILLA llegó con importes que el
/// proceso no reemplaza— y <c>inconsistencias.log</c> seguía vacío porque ese aviso no escribía nada en ninguna
/// bitácora: se quedaba en la pantalla y desaparecía al cerrarla.
/// </summary>
/// <remarks>
/// Se corre la comprobación previa con la sonda real del producto sobre libros reales y después se lee el archivo
/// del día. Los libros traen los mismos importes en la BASE y en la PLANILLA, así que el cruce no encuentra ningún
/// conflicto: lo único que hay para registrar es lo que la sonda detectó antes de empezar.
/// </remarks>
[Collection(LogCollection.Name)]
public sealed class StartInconsistencyLogTests : IDisposable
{
    private const string BaseSheet = "AGOSTO";
    private const string PlanillaSheet = "AGOSTO 2026";
    private const string Cedula = "900000001";

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private readonly TempDirectory _files = new();
    private readonly TempDirectory _logs = new();
    private readonly FakeRunConfigurationStore _store = new();
    private readonly FakeConfirmationDialog _dialog = new();
    private readonly ILogger _previous;
    private readonly AppPaths _paths;
    private readonly ExecutionViewModel _execution;

    public StartInconsistencyLogTests()
    {
        _paths = new AppPaths(_logs.Path);
        _previous = Log.Logger;
        Log.Logger = FonPrebelLogging.CreateConfiguration(_paths).CreateLogger();

        string basePath = WorkbookFile.Create(
            Path.Combine(_files.Path, "BASE ASEGURADOS 2026.xlsx"),
            SheetPlan.With(BaseSheet, BaseRow(2, "111", "1000"), BaseRow(3, "222", "2000")));

        string planillaPath = WorkbookFile.Create(
            Path.Combine(_files.Path, "PLANILLA DE COBROS 2026.xlsx"),
            SheetPlan.With(
                PlanillaSheet,
                PlanillaRow(2, "111", "1000"),
                PlanillaRow(3, "222", "2000")));

        _store[AppConfigurationKeys.ConsolidadoPath] = basePath;
        _store[AppConfigurationKeys.PlanillaPath] = planillaPath;
        _store[AppConfigurationKeys.ConsolidatedSheet] = BaseSheet;
        _store[AppConfigurationKeys.PlanillaSheet] = PlanillaSheet;

        OpenXmlWorkbookReader reader = new();
        ConfigurationReadinessGate gate = new();

        _execution = new ExecutionViewModel(
            gate,
            configurationStore: _store,
            workbookReader: reader,
            fillCalculator: new PlanillaFillCalculator(),
            workbookWriter: new OpenXmlWorkbookWriter(),
            confirmationDialog: _dialog,
            paths: _paths,
            startReadinessProbe: new StartReadinessProbe(reader));
    }

    public void Dispose()
    {
        _execution.Dispose();

        Log.CloseAndFlush();
        Log.Logger = _previous;

        _files.Dispose();
        _logs.Dispose();
    }

    /// <summary>
    /// Regla 3: la PLANILLA que llega con importes queda en la pantalla **y** en la bitácora de incongruencias, con
    /// su archivo, su hoja, cuántas filas son y por qué hay que vaciarlas.
    /// </summary>
    [Fact]
    public async Task The_planilla_arriving_with_amounts_leaves_its_line_in_the_inconsistency_log()
    {
        await _execution.RefreshCommand.ExecuteAsync(null);
        await WaitUntilIdleAsync();

        Assert.True(_execution.HasFilledPolicyCells, "el aviso previo de la PLANILLA tiene que estar en pantalla.");

        IReadOnlyList<string> lines = LogFileReader.ReadLastLines(_paths.InconsistencyLogPath(Today), 20);

        string line = Assert.Single(lines);

        Assert.Contains($"PLANILLA «{PlanillaSheet}»", line, StringComparison.Ordinal);
        Assert.Contains("PLANILLA DE COBROS 2026.xlsx", line, StringComparison.Ordinal);
        Assert.Contains("2 filas de póliza", line, StringComparison.Ordinal);
        Assert.Contains("CUOTA MENSUAL", line, StringComparison.Ordinal);
        Assert.Contains("no reemplaza", line, StringComparison.Ordinal);

        // La misma línea queda en la bitácora del día como aviso, para seguir la corrida de principio a fin.
        Assert.Contains(
            LogFileReader.ReadLastLines(_paths.ExecutionLogPath(Today), 50),
            text => text.Contains("2 filas de póliza", StringComparison.Ordinal));

        // Y no se repite en cada refresco: la pantalla relee su estado muchas veces y la bitácora no es un eco.
        await _execution.RefreshCommand.ExecuteAsync(null);
        await WaitUntilIdleAsync();

        Assert.Single(LogFileReader.ReadLastLines(_paths.InconsistencyLogPath(Today), 20));
    }

    private async Task WaitUntilIdleAsync()
    {
        for (int attempt = 0; attempt < 500 && _execution.RefreshCommand.IsRunning; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.False(_execution.RefreshCommand.IsRunning, "La comprobación previa no terminó a tiempo.");
    }

    private static RowPlan BaseRow(uint row, string poliza, string cuota) => RowPlan.At(
        row,
        CellPlan.Text("B", Cedula),
        CellPlan.Text("C", "JUBILADO"),
        CellPlan.Text("D", "PENSIÓN"),
        CellPlan.Text("E", "SURA"),
        CellPlan.Text("F", "PRIMA PÓLIZA SALUD"),
        CellPlan.Text("G", poliza),
        CellPlan.Number("H", cuota));

    private static RowPlan PlanillaRow(uint row, string poliza, string cuota) => RowPlan.At(
        row,
        CellPlan.Text("B", Cedula),
        CellPlan.Text("C", "JUBILADO"),
        CellPlan.Text("D", "PENSIÓN"),
        CellPlan.Text("E", "SURA"),
        CellPlan.Text("F", "PRIMA PÓLIZA SALUD"),
        CellPlan.Text("G", poliza),
        CellPlan.Number("H", cuota));
}
