using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Configuration;
using FonPrebel.Tests.Presentation;
using FonPrebel.Tests.Excel;
using Serilog;
using Xunit;

namespace FonPrebel.Tests.Logging;

/// <summary>
/// §2.29 (spec 0.30, regla 3): toda incongruencia detectada deja su línea. El analista vio las incongruencias en
/// la pantalla y <c>inconsistencias.log</c> seguía vacío, así que la prueba corre un plan con conflictos de verdad
/// —libros reales, calculadora y escritor del producto— y después lee el archivo del día, no la pantalla.
/// </summary>
/// <remarks>
/// Lo que se comprueba afuera de la corrida, nunca dentro de un gancho que la propia fase pueda absorber (§2.29
/// tal como lo reporta el analista): acá se espera a que la corrida termine y recién entonces se leen las líneas.
/// </remarks>
[Collection(LogCollection.Name)]
public sealed class ConflictRunInconsistencyTests : IDisposable
{
    internal const string BaseSheet = "AGOSTO";

    internal const string PlanillaSheet = "AGOSTO 2026";

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private readonly TempDirectory _files = new();
    private readonly TempDirectory _logs = new();
    private readonly ILogger _previous;
    private readonly FakeRunConfigurationStore _store = new();
    private readonly FakeConfirmationDialog _dialog = new();
    private readonly ExecutionViewModel _execution;

    public ConflictRunInconsistencyTests()
    {
        Paths = new AppPaths(_logs.Path);
        _previous = Log.Logger;
        Log.Logger = FonPrebelLogging.CreateConfiguration(Paths).CreateLogger();

        BasePath = WorkbookFile.Create(Path.Combine(_files.Path, "BASE ASEGURADOS 2026.xlsx"), BasePlan());
        PlanillaPath = WorkbookFile.Create(Path.Combine(_files.Path, "PLANILLA DE COBROS 2026.xlsx"), PlanillaPlan());

        _store[AppConfigurationKeys.ConsolidadoPath] = BasePath;
        _store[AppConfigurationKeys.PlanillaPath] = PlanillaPath;
        _store[AppConfigurationKeys.ConsolidatedSheet] = BaseSheet;
        _store[AppConfigurationKeys.PlanillaSheet] = PlanillaSheet;

        Gate = new ConfigurationReadinessGate();
        _execution = new ExecutionViewModel(
            Gate,
            configurationStore: _store,
            workbookReader: new OpenXmlWorkbookReader(),
            fillCalculator: new PlanillaFillCalculator(),
            workbookWriter: new OpenXmlWorkbookWriter(),
            confirmationDialog: _dialog,
            paths: Paths);
    }

    internal AppPaths Paths { get; }

    internal ConfigurationReadinessGate Gate { get; }

    internal string BasePath { get; }

    internal string PlanillaPath { get; }

    /// <summary>Las líneas reales de <c>inconsistencias.log</c> del día.</summary>
    internal IReadOnlyList<string> InconsistencyLines() =>
        LogFileReader.ReadLastLines(Paths.InconsistencyLogPath(Today), 200);

    internal async Task RunAsync()
    {
        Gate.Report(true);

        await _execution.StartCommand.ExecuteAsync(null);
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
    /// Regla 3: el conflicto de importes deja su línea con los dos importes, el grupo sin tocar y la fila que
    /// quedó sin completar también, en el archivo real del día.
    /// </summary>
    [Fact]
    public async Task A_run_with_conflicts_writes_every_inconsistency_into_the_file()
    {
        await RunAsync();

        IReadOnlyList<string> lines = InconsistencyLines();

        Assert.Contains(
            lines,
            line => line.Contains("CUOTA MENSUAL", StringComparison.Ordinal)
                    && line.Contains("la PLANILLA dice 999,00", StringComparison.Ordinal)
                    && line.Contains("la BASE dice 1.000,00", StringComparison.Ordinal));

        Assert.Contains(
            lines,
            line => line.Contains("fila 2", StringComparison.Ordinal)
                    && line.Contains("no se completó", StringComparison.Ordinal)
                    && line.Contains("cédula 900000001", StringComparison.Ordinal)
                    && line.Contains("póliza 111", StringComparison.Ordinal));

        Assert.Contains(
            lines,
            line => line.Contains("fila 3", StringComparison.Ordinal)
                    && line.Contains("no se completó", StringComparison.Ordinal)
                    && line.Contains("cédula 900000001", StringComparison.Ordinal)
                    && line.Contains("póliza 222", StringComparison.Ordinal));

        // La pantalla mostró la incongruencia y el archivo la tiene: nada se quedó en el aviso.
        Assert.True(_execution.HasIncompleteCellsAlert, "la corrida tiene que haber informado grupos sin completar.");
    }

    /// <summary>
    /// La BASE trae una cuota por póliza; la PLANILLA escribe otro importe en el primer grupo —el conflicto— y un
    /// valor vacío en el tercero, que sí se completa.
    /// </summary>
    private static SheetPlan BasePlan() => SheetPlan.With(
        BaseSheet,
        BaseRow(2, "900000001", "111", "1000"),
        BaseRow(3, "900000002", "333", "500"));

    private static SheetPlan PlanillaPlan() => SheetPlan.With(
        PlanillaSheet,
        PlanillaRow(2, "900000001", "111", "999"),
        PlanillaRow(3, "900000001", "222", null),
        PlanillaRow(4, "900000002", "333", null));

    private static RowPlan BaseRow(uint row, string cedula, string poliza, string cuota) => RowPlan.At(
        row,
        CellPlan.Text("B", cedula),
        CellPlan.Text("C", "JUBILADO"),
        CellPlan.Text("D", "PENSIÓN"),
        CellPlan.Text("E", "SURA"),
        CellPlan.Text("F", "PRIMA PÓLIZA SALUD"),
        CellPlan.Text("G", poliza),
        CellPlan.Number("H", cuota));

    private static RowPlan PlanillaRow(uint row, string cedula, string poliza, string? cuota)
    {
        List<CellPlan> cells =
        [
            CellPlan.Text("B", cedula),
            CellPlan.Text("C", "JUBILADO"),
            CellPlan.Text("D", "PENSIÓN"),
            CellPlan.Text("E", "SURA"),
            CellPlan.Text("F", "PRIMA PÓLIZA SALUD"),
            CellPlan.Text("G", poliza),
        ];

        if (cuota is not null)
        {
            cells.Add(CellPlan.Number("H", cuota));
        }

        return RowPlan.At(row, [.. cells]);
    }
}
