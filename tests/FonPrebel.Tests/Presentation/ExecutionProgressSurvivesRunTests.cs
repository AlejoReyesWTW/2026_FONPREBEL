using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S89 (spec 0.38, §2.24): terminada una corrida —bien, cancelada o con error— los anillos, porcentajes y
/// contadores de fases de la pantalla Ejecución vuelven a 0, también después de un refresco. El estado visible de
/// la última acción de cada fase se conserva; el resultado real del lote vive en la base y en el Historial.
/// </summary>
public sealed class ExecutionProgressSurvivesRunTests
{
    [Fact]
    public async Task After_a_completed_run_every_phase_ring_is_back_at_zero_even_after_refresh()
    {
        using RunFixture fixture = CompletedRunFixture();

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        AssertAllRingsAtZero(fixture.Execution);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReadPhase.StateLabel);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.CompletePhase.StateLabel);

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        AssertAllRingsAtZero(fixture.Execution);
    }

    [Fact]
    public async Task A_phase_that_never_ran_stays_at_zero_after_the_run_ends()
    {
        using RunFixture fixture = CompletedRunFixture();

        await fixture.Execution.StartCommand.ExecuteAsync(null);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(0, fixture.Execution.Phases[3].ClosedCount);
        Assert.Equal(0, fixture.Execution.Phases[4].ClosedCount);
        Assert.Equal("0", fixture.Execution.Phases[3].PercentText);
    }

    [Fact]
    public async Task After_a_cancelled_run_the_rings_return_to_zero_and_the_cancelled_phase_stays_visible()
    {
        using CancelRunFixture fixture = new();

        fixture.Dialog.CancelResponse = true;
        fixture.Dialog.WhileConfirmingWrite = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        AssertAllRingsAtZero(fixture.Execution);
        Assert.Equal(RunPhaseItem.CancelledState, fixture.Execution.CompletePhase.StateLabel);

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        AssertAllRingsAtZero(fixture.Execution);
    }

    [Fact]
    public async Task After_a_failed_run_every_ring_returns_to_zero_and_the_failed_phase_stays_visible()
    {
        using RunFixture fixture = CompletedRunFixture();
        fixture.Writer.Failure = new WorkbookWriteException("la verificación posterior no coincidió");

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(RunPhaseItem.FailedState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReadPhase.StateLabel);

        AssertAllRingsAtZero(fixture.Execution);

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        AssertAllRingsAtZero(fixture.Execution);
    }

    private static void AssertAllRingsAtZero(FonPrebel.Presentation.ViewModels.ExecutionViewModel screen)
    {
        Assert.Equal(0, screen.RunProgress.ClosedCount);
        Assert.Equal(0, screen.RunProgress.Percent);
        Assert.Equal("0", screen.RunProgress.PercentText);

        foreach (ExecutionPhaseItem phase in screen.Phases)
        {
            Assert.Equal(0, phase.ClosedCount);
            Assert.Equal(0, phase.Progress.Percent);
            Assert.Equal("0", phase.PercentText);
            Assert.All(phase.Steps, row => Assert.Equal(0, row.Percent));
        }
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
