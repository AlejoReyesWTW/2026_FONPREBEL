using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// §2.24 (spec 0.25) «El avance no se borra al terminar»: terminada una corrida —bien, cancelada o con error— los
/// anillos y sus tooltips se quedan con el avance que cada fase tuvo. Ninguna fase que corrió vuelve a 0 %, y un
/// refresco de la pantalla no la borra: lo que se muestra es el avance de la corrida, no una foto vieja del lote.
/// </summary>
/// <remarks>
/// Las pruebas leen lo que la pantalla expone —el avance de cada ítem de fase, su texto y su estado—, no la vista:
/// la decisión de qué fuente gana vive en un solo lugar del ViewModel y se comprueba por el refresco real.
/// </remarks>
public sealed class ExecutionProgressSurvivesRunTests
{
    /// <summary>Sin lote en la base: es lo que queda después de que la corrida cierra el suyo como completado.</summary>
    private const int ReadingClosed = 4;
    private const int CompletingClosed = 7;

    [Fact]
    public async Task After_a_completed_run_each_phase_keeps_its_percentage_and_its_status()
    {
        using RunFixture fixture = CompletedRunFixture();

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(ReadingClosed, fixture.Execution.Phases[0].ClosedCount);
        Assert.Equal(CompletingClosed, fixture.Execution.Phases[1].ClosedCount);

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        ExecutionPhaseItem reading = fixture.Execution.Phases[0];
        ExecutionPhaseItem completing = fixture.Execution.Phases[1];

        Assert.Equal(ReadingClosed, reading.ClosedCount);
        Assert.Equal("80", reading.PercentText);
        Assert.Equal(80, reading.Progress.Percent);
        Assert.Equal(CompletingClosed, completing.ClosedCount);
        Assert.Equal("87,5", completing.PercentText);

        // El tooltip del anillo —el estado de la fase— tampoco se queda vacío ni vuelve a "Sin lote".
        Assert.Equal("Completada", reading.StatusLabel);
        Assert.Equal("COMPLETADA", reading.StatusName);
        Assert.Equal("Completada", completing.StatusLabel);
        Assert.Equal("COMPLETADA", completing.StatusName);

        // La barra general suma lo que la corrida hizo —las dos fases que corrieron y la fase 3 omitida—, no cero.
        Assert.Equal(ReadingClosed + CompletingClosed + 5, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal(64, fixture.Execution.RunProgress.Percent);
    }

    [Fact]
    public async Task A_phase_that_never_ran_still_reads_its_persisted_state_after_the_run_ends()
    {
        using RunFixture fixture = CompletedRunFixture();

        await fixture.Execution.StartCommand.ExecuteAsync(null);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        // Las fases 4 y 5 no corrieron en esta sesión: se leen del lote, como antes.
        Assert.Equal(0, fixture.Execution.Phases[3].ClosedCount);
        Assert.Equal(0, fixture.Execution.Phases[4].ClosedCount);
        Assert.Equal(ExecutionLabels.NoBatchStatus, fixture.Execution.Phases[3].StatusLabel);
    }

    [Fact]
    public async Task After_a_cancelled_run_the_cancelled_phase_keeps_what_it_did_and_reads_cancelled()
    {
        using CancelRunFixture fixture = new();

        fixture.Dialog.CancelResponse = true;
        fixture.Dialog.WhileConfirmingWrite = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        int closedWhenCancelled = fixture.Execution.Phases[1].ClosedCount;

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(closedWhenCancelled, fixture.Execution.Phases[1].ClosedCount);
        Assert.NotEqual(0, fixture.Execution.Phases[0].ClosedCount);
        Assert.Equal("Cancelada", fixture.Execution.Phases[1].StatusLabel);
    }

    [Fact]
    public async Task After_a_failed_run_the_phase_that_failed_keeps_its_numbers_and_reads_failed()
    {
        using RunFixture fixture = CompletedRunFixture();
        fixture.Writer.Failure = new WorkbookWriteException("la verificación posterior no coincidió");

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(RunPhaseItem.FailedState, fixture.Execution.CompletePhase.StateLabel);

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        // La fase 1 ya había terminado: conserva sus cuatro partes y su estado.
        Assert.Equal(ReadingClosed, fixture.Execution.Phases[0].ClosedCount);
        Assert.Equal("Completada", fixture.Execution.Phases[0].StatusLabel);

        // La fase 2 falló con tres partes cerradas: no se devuelve a cero ni se lee como pendiente.
        Assert.Equal(3, fixture.Execution.Phases[1].ClosedCount);
        Assert.Equal("Fallida", fixture.Execution.Phases[1].StatusLabel);
        Assert.Equal("FALLIDA", fixture.Execution.Phases[1].StatusName);
    }

    /// <summary>La corrida completa de las fases 1 y 2 sobre el estado vacío: la base ya no tiene el lote.</summary>
    private static RunFixture CompletedRunFixture()
    {
        RunFixture fixture = new(stateQuery: new EmptyBatchQuery());
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            []);

        return fixture;
    }

    /// <summary>Estado persistido sin lote activo ni reanudable: la corrida cerró el suyo.</summary>
    private sealed class EmptyBatchQuery : IBatchStateQuery
    {
        public Task<BatchStateSnapshot?> GetBatchAsync(int batchId, CancellationToken cancellationToken = default) =>
            Task.FromResult<BatchStateSnapshot?>(null);

        public Task<BatchStateSnapshot?> GetActiveBatchAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<BatchStateSnapshot?>(null);

        public Task<IReadOnlyList<BatchSummary>> ListBatchesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BatchSummary>>([]);

        public Task<RecoverableExecution?> FindResumableAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<RecoverableExecution?>(null);

        public Task<PlanillaRestorePoint?> FindPlanillaRestoreAsync(
            int executionId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<PlanillaRestorePoint?>(null);
    }
}
