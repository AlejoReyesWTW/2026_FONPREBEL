using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S51 (A59): el proceso de las fases 1 y 2 corre desde la pantalla Ejecución. El botón INICIAR, con la
/// configuración mínima completa, lee la hoja configurada de la BASE y la de la PLANILLA, cuenta las filas,
/// arma el llenado y —con la confirmación del analista— escribe la PLANILLA en su lugar. Con conflictos o
/// columnas faltantes informa y no escribe; si el analista no confirma, tampoco.
/// </summary>
/// <remarks>
/// Todas las pruebas usan dobles: ningún libro real se abre ni se escribe, y la pantalla no guarda nada en
/// SQLite —la persistencia de las fases es otra unidad de trabajo—.
/// </remarks>
public sealed class ExecutionRunTests
{
    private const string BasePath = RunFixture.BasePath;
    private const string PlanillaPath = RunFixture.PlanillaPath;
    private const string SheetName = RunFixture.SheetName;

    /// <summary>
    /// Con el gate del Anexo D cerrado el botón no hace nada: no lee, no pregunta y no escribe. La pantalla
    /// queda como estaba, con las dos fases pendientes.
    /// </summary>
    [Fact]
    public async Task With_the_gate_closed_starting_reads_nothing_asks_nothing_and_writes_nothing()
    {
        using RunFixture fixture = new();

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(0, fixture.Reader.ReadCalls);
        Assert.Equal(0, fixture.Calculator.BuildCalls);
        Assert.Equal(0, fixture.Writer.ApplyCalls);
        Assert.Equal(0, fixture.Dialog.RequestCount);
        Assert.Equal(RunPhaseItem.PendingState, fixture.Execution.ReadPhase.StateLabel);
        Assert.Equal(RunPhaseItem.PendingState, fixture.Execution.CompletePhase.StateLabel);
        Assert.False(fixture.Execution.HasRunReport);
        Assert.False(fixture.Execution.HasRunResult);
    }

    /// <summary>El botón queda habilitado sólo cuando la configuración mínima está completa.</summary>
    [Fact]
    public void The_start_button_is_enabled_only_with_the_minimum_configuration_complete()
    {
        using RunFixture fixture = new();

        Assert.False(fixture.Execution.CanStart);
        Assert.False(fixture.Execution.StartCommand.CanExecute(null));

        fixture.Gate.Report(true);

        Assert.True(fixture.Execution.CanStart);
        Assert.True(fixture.Execution.StartCommand.CanExecute(null));
    }

    /// <summary>
    /// Fase 1 — Lectura: se lee la hoja configurada de la BASE y la de la PLANILLA, y la pantalla dice qué
    /// se leyó de cada libro con su cantidad de filas.
    /// </summary>
    [Fact]
    public async Task The_first_phase_says_what_was_read_from_each_book()
    {
        using RunFixture fixture = new();
        fixture.Reader.BaseRows = 3;
        fixture.Reader.PlanillaRows = 2;
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWithOneCuota();

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(
            [(BasePath, SheetName), (PlanillaPath, SheetName)],
            fixture.Reader.RequestedSheets);

        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReadPhase.StateLabel);
        Assert.Contains("BASE", fixture.Execution.ReadPhase.Detail, StringComparison.Ordinal);
        Assert.Contains("«AGOSTO»", fixture.Execution.ReadPhase.Detail, StringComparison.Ordinal);
        Assert.Contains("3 filas", fixture.Execution.ReadPhase.Detail, StringComparison.Ordinal);
        Assert.Contains("PLANILLA", fixture.Execution.ReadPhase.Detail, StringComparison.Ordinal);
        Assert.Contains("2 filas", fixture.Execution.ReadPhase.Detail, StringComparison.Ordinal);
    }

    /// <summary>Con trabajo y la confirmación del analista se escribe una sola vez, en la PLANILLA.</summary>
    [Fact]
    public async Task Confirming_writes_once_on_the_planilla_path()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWithOneCuota();

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.Dialog.RequestCount);
        Assert.Equal(1, fixture.Writer.ApplyCalls);
        Assert.Equal(PlanillaPath, fixture.Writer.LastPath);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReadPhase.StateLabel);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Contains("quedó completa", fixture.Execution.RunResultText, StringComparison.Ordinal);
    }

    /// <summary>La confirmación nombra la ruta, las cuotas, los totales, las combinaciones y la sobrescritura.</summary>
    [Fact]
    public async Task The_confirmation_names_the_file_the_counts_and_that_it_is_overwritten_in_place()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWithOneCuota();

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        string message = fixture.Dialog.LastMessage;

        Assert.Contains(PlanillaPath, message, StringComparison.Ordinal);
        Assert.Contains("Cuotas a completar: 1", message, StringComparison.Ordinal);
        Assert.Contains("Totales por grupo", message, StringComparison.Ordinal);
        Assert.Contains("Celdas a combinar", message, StringComparison.Ordinal);
        Assert.Contains("se sobrescribe en el lugar", message, StringComparison.Ordinal);
    }

    /// <summary>Si el analista no confirma, no se escribe nada y la pantalla lo dice.</summary>
    [Fact]
    public async Task Declining_the_confirmation_writes_nothing_and_says_so()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWithOneCuota();
        fixture.Dialog.Response = false;

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.Dialog.RequestCount);
        Assert.Equal(0, fixture.Writer.ApplyCalls);
        Assert.Contains("no se confirmó", fixture.Execution.RunResultText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Una columna obligatoria que falta también se informa sin escribir y sin preguntar.</summary>
    [Fact]
    public async Task A_missing_column_is_reported_and_nothing_is_written()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanillaFillPlan.Blocked(["Falta la columna #POLIZA."]);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(0, fixture.Writer.ApplyCalls);
        Assert.Equal(0, fixture.Dialog.RequestCount);
        Assert.Equal(RunPhaseItem.FailedState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Contains("columnas", fixture.Execution.RunResultText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Sin trabajo la pantalla lo dice y no escribe ni pregunta.</summary>
    [Fact]
    public async Task With_nothing_to_complete_nothing_is_written()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan([], [], [], [], [], []);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(0, fixture.Writer.ApplyCalls);
        Assert.Equal(0, fixture.Dialog.RequestCount);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Contains("No se escribió nada", fixture.Execution.RunResultText, StringComparison.Ordinal);
    }

    /// <summary>Un libro que no se puede leer deja la fase 1 con error y no se escribe nada.</summary>
    [Fact]
    public async Task A_book_that_cannot_be_read_leaves_the_first_phase_with_an_error_and_writes_nothing()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWithOneCuota();
        fixture.Reader.Failure = new WorkbookReadException("el archivo no existe");

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(RunPhaseItem.FailedState, fixture.Execution.ReadPhase.StateLabel);
        Assert.Contains("no existe", fixture.Execution.ReadPhase.Detail, StringComparison.Ordinal);
        Assert.Equal(RunPhaseItem.PendingState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Equal(0, fixture.Writer.ApplyCalls);
    }

    /// <summary>Mientras el proceso corre el botón queda deshabilitado: no se inicia dos veces.</summary>
    [Fact]
    public async Task The_start_button_is_disabled_while_the_process_runs()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWithOneCuota();

        bool? canStartWhileReading = null;
        fixture.Reader.WhileReading = () => canStartWhileReading = fixture.Execution.CanStart;

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.False(canStartWhileReading);
        Assert.True(fixture.Execution.CanStart);
    }

    /// <summary>
    /// El informe de la fase 2 se escribe en palabras del negocio: BASE y PLANILLA, cuotas, totales,
    /// combinaciones, filas sin dato y conflictos.
    /// </summary>
    [Fact]
    public async Task The_report_speaks_of_the_base_and_the_planilla_with_its_counts()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [new PlanillaFillValue(3, "TOTAL MENSUAL POLIZA", "10")],
            [],
            [new PlanillaFillSkip(4, "la fila no tiene datos en la BASE")],
            [],
            []);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        string report = fixture.Execution.RunReportText;

        Assert.True(fixture.Execution.HasRunReport);
        Assert.Contains("BASE:", report, StringComparison.Ordinal);
        Assert.Contains("PLANILLA:", report, StringComparison.Ordinal);
        Assert.Contains("Cuotas a completar: 1", report, StringComparison.Ordinal);
        Assert.Contains("Totales por grupo: 1", report, StringComparison.Ordinal);
        Assert.Contains("Combinaciones", report, StringComparison.Ordinal);
        Assert.Contains("Filas sin dato", report, StringComparison.Ordinal);
        Assert.Contains("Conflictos: 0", report, StringComparison.Ordinal);
        Assert.DoesNotContain("Consolidado", report, StringComparison.OrdinalIgnoreCase);
    }

    private static PlanillaFillPlan PlanWithOneCuota() =>
        new([new PlanillaFillValue(3, "CUOTA MENSUAL", "10")], [], [], [], [], []);

    /// <summary>Un error que no se esperaba deja la fase con error, con el motivo, y no escribe nada.</summary>
    [Fact]
    public async Task An_unexpected_error_stops_the_process_with_the_reason_and_writes_nothing()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Failure = new InvalidOperationException("la PLANILLA cambió mientras se leía");

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReadPhase.StateLabel);
        Assert.Equal(RunPhaseItem.FailedState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Contains("se detuvo", fixture.Execution.RunResultText, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Writer.ApplyCalls);
        Assert.Equal(0, fixture.Dialog.RequestCount);
    }

    /// <summary>
    /// La corrida no guarda nada: no crea lote, no escribe ejecuciones ni filas de fase. El avance de las dos
    /// fases vive en memoria y la persistencia de la ejecución por lote es otra unidad de trabajo.
    /// </summary>
    [Fact]
    public async Task Running_the_two_phases_leaves_the_local_database_without_batches_or_phases()
    {
        using TestDatabase database = new();
        database.Migrate();

        AppConfigurationStore store = new(database.Factory, NullLogger<AppConfigurationStore>.Instance);
        await store.WriteTextAsync(AppConfigurationKeys.ConsolidadoPath, BasePath);
        await store.WriteTextAsync(AppConfigurationKeys.PlanillaPath, PlanillaPath);
        await store.WriteTextAsync(AppConfigurationKeys.ConsolidatedSheet, SheetName);
        await store.WriteTextAsync(AppConfigurationKeys.PlanillaSheet, SheetName);

        ConfigurationReadinessGate gate = new();
        gate.Report(true);

        FakeWorkbookReader reader = new();
        FakeFillCalculator calculator = new() { Plan = PlanWithOneCuota() };
        FakeWorkbookWriter writer = new();
        FakeConfirmationDialog dialog = new();

        using ExecutionViewModel execution = new(gate, null, null, store, reader, calculator, writer, dialog);

        await execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(1, writer.ApplyCalls);

        using AppDbContext context = database.CreateContext();

        Assert.Empty(context.Batches);
        Assert.Empty(context.BatchExecutions);
        Assert.Empty(context.PhaseExecutions);
        Assert.Empty(context.BatchRecipients);
    }
}
