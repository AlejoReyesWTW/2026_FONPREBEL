using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Presentation;

namespace FonPrebel.Tests.Presentation.Execution;

/// <summary>
/// A74: la corrida marca los subprocesos que de verdad hace. Los que la aplicación todavía no hace quedan
/// pendientes —y eso es la señal que el anillo muestra—, mientras que una fase que no se ejecuta por falta de
/// configuración se marca cerrada por omisión, como pide §2.24.1.
/// </summary>
public sealed class RunProgressWiringTests
{
    /// <summary>Los once que una corrida completa de las fases 1 y 2 cierra.</summary>
    private static readonly PhaseSubprocess[] ExpectedClosed =
    [
        PhaseSubprocess.Phase1ReadsBase,
        PhaseSubprocess.Phase1ReadsPlanilla,
        PhaseSubprocess.Phase1CountsRows,
        PhaseSubprocess.Phase1ChecksDestinationNotLocked,
        PhaseSubprocess.Phase2BuildsIndex,
        PhaseSubprocess.Phase2SetsAsideInconsistencies,
        PhaseSubprocess.Phase2ConfirmsWrite,
        PhaseSubprocess.Phase2BacksUpWorkbook,
        PhaseSubprocess.Phase2WritesValues,
        PhaseSubprocess.Phase2VerifiesWrite,
        PhaseSubprocess.Phase2ReplacesWorkbook,
    ];


    /// <summary>
    /// T1: la corrida completa de las fases 1 y 2 cierra sus once subprocesos, y la fase 3 —sin carpeta de
    /// salida configurada en esta corrida— se omite con sus cinco partes en ámbar (§2.24.1 y §2.25.3). Las
    /// fases 4 y 5 siguen sin ejecutarse.
    /// </summary>
    [Fact]
    public async Task While_the_first_two_phases_run_their_subprocesses_close_and_at_the_end_the_rings_return_to_zero()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            []);

        int readingClosed = 0;
        int completingClosed = 0;
        SubprocessState? lockCheckState = null;
        SubprocessState? recordsState = null;
        int phase4Closed = -1;
        int phase5Closed = -1;

        fixture.Writer.WhileWriting = () =>
        {
            RunProgress live = fixture.Execution.RunProgress;

            readingClosed = live.For(1).ClosedCount;
            completingClosed = live.For(2).ClosedCount;
            lockCheckState = live.For(1).StateOf(PhaseSubprocess.Phase1ChecksDestinationNotLocked);
            recordsState = live.For(2).StateOf(PhaseSubprocess.Phase2RecordsBatch);
            phase4Closed = live.For(4).ClosedCount;
            phase5Closed = live.For(5).ClosedCount;
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        // Mientras la fase 2 escribe, la fase 1 ya cerró sus cuatro partes y la fase 2 lleva sus tres primeras.
        Assert.Equal(4, readingClosed);
        Assert.Equal(3, completingClosed);
        Assert.Equal(SubprocessState.Closed, lockCheckState);
        Assert.Equal(SubprocessState.Pending, recordsState);
        Assert.Equal(0, phase4Closed);
        Assert.Equal(0, phase5Closed);
        Assert.Equal(RunPhaseItem.OmittedState, fixture.Execution.PdfPhase.StateLabel);

        // S89: al terminar la corrida los anillos y contadores vuelven a 0.
        RunProgress progress = fixture.Execution.RunProgress;

        Assert.Equal(0, progress.ClosedCount);
        Assert.Equal(0, progress.Percent);
        Assert.All(SubprocessCatalog.All, step =>
            Assert.NotEqual(SubprocessState.Closed, StateOf(progress, step.Id)));
        Assert.Empty(progress.OmittedPhases);
        Assert.All(ExpectedClosed, id => Assert.NotEqual(SubprocessState.Closed, StateOf(progress, id)));
    }

    [Fact]
    public async Task Declining_the_confirmation_leaves_the_confirmation_subprocess_pending_while_it_runs()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            []);
        fixture.Dialog.Response = false;

        int closedAtConfirmation = 0;
        SubprocessState? confirmsAtConfirmation = null;

        fixture.Dialog.WhileConfirming = () =>
        {
            RunProgress live = fixture.Execution.RunProgress;

            closedAtConfirmation = live.For(2).ClosedCount;
            confirmsAtConfirmation = live.For(2).StateOf(PhaseSubprocess.Phase2ConfirmsWrite);
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(2, closedAtConfirmation);
        Assert.Equal(SubprocessState.Current, confirmsAtConfirmation);

        // S89: al terminar la corrida los anillos y contadores vuelven a 0.
        RunProgress progress = fixture.Execution.RunProgress;

        Assert.Equal(0, progress.ClosedCount);
        Assert.Equal(0, progress.For(2).ClosedCount);
        Assert.DoesNotContain(PhaseSubprocess.Phase2ReplacesWorkbook, Closed(progress));
        Assert.Equal(RunPhaseItem.CancelledState, fixture.Execution.CompletePhase.StateLabel);
    }

    [Fact]
    public async Task A_book_that_cannot_be_read_leaves_the_reading_subprocess_pending()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Reader.Failure = new WorkbookReadException("no existe");

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        RunProgress progress = fixture.Execution.RunProgress;

        Assert.Equal(0, progress.ClosedCount);
        Assert.Equal(
            SubprocessState.Current,
            progress.For(1).StateOf(PhaseSubprocess.Phase1ReadsBase));
        Assert.Equal(0, progress.For(2).ClosedCount);
    }

    /// <summary>El estado del subproceso en su fase, sin tener que saber a cuál pertenece.</summary>
    private static SubprocessState StateOf(RunProgress progress, PhaseSubprocess id) =>
        progress.For(SubprocessCatalog.All.Single(step => step.Id == id).Phase).StateOf(id);

    /// <summary>Los subprocesos cerrados, recorriendo las cinco fases.</summary>
    private static IEnumerable<PhaseSubprocess> Closed(RunProgress progress) =>
        SubprocessCatalog.All
            .Where(step => progress.For(step.Phase).StateOf(step.Id) == SubprocessState.Closed)
            .Select(step => step.Id);
}
