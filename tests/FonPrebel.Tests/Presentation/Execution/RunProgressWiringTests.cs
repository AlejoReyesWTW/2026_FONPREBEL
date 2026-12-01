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

    /// <summary>Los dos que la aplicación todavía no hace: quedan en A77.</summary>
    private static readonly PhaseSubprocess[] ExpectedPending =
    [
        PhaseSubprocess.Phase1RecordsBatch,
        PhaseSubprocess.Phase2RecordsBatch,
    ];

    /// <summary>
    /// T1: la corrida completa de las fases 1 y 2 cierra sus once subprocesos, y la fase 3 —sin carpeta de
    /// salida configurada en esta corrida— se omite con sus cinco partes en ámbar (§2.24.1 y §2.25.3). Las
    /// fases 4 y 5 siguen sin ejecutarse.
    /// </summary>
    [Fact]
    public async Task After_a_full_run_the_first_two_phases_close_and_the_pdf_phase_is_omitted()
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

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        RunProgress progress = fixture.Execution.RunProgress;

        Assert.Equal(16, progress.ClosedCount);
        Assert.Equal(64, progress.Percent);
        Assert.Equal(4, progress.For(1).ClosedCount);
        Assert.Equal(7, progress.For(2).ClosedCount);

        // Sin carpeta de salida la fase 3 no se ejecuta: sus cinco subprocesos quedan cerrados por omisión.
        Assert.Equal(5, progress.For(3).ClosedCount);
        Assert.Equal(5, progress.For(3).OmittedCount);
        Assert.Contains(3, progress.OmittedPhases);
        Assert.Equal(0, progress.For(4).ClosedCount);
        Assert.Equal(0, progress.For(5).ClosedCount);

        Assert.All(
            ExpectedClosed,
            id => Assert.Equal(SubprocessState.Closed, StateOf(progress, id)));
        // Ninguno de los tres que faltan cuenta como cerrado: sus partes del anillo quedan vacías.
        Assert.All(
            ExpectedPending,
            id => Assert.NotEqual(SubprocessState.Closed, StateOf(progress, id)));

        // Lo que sigue en cada fase es lo que la aplicación todavía no hace; el registro del lote de la fase 1
        // espera detrás de la comprobación del archivo.
        Assert.Equal(
            SubprocessState.Current,
            progress.For(1).StateOf(PhaseSubprocess.Phase1RecordsBatch));
        Assert.Equal(
            SubprocessState.Closed,
            progress.For(1).StateOf(PhaseSubprocess.Phase1ChecksDestinationNotLocked));
        Assert.Equal(
            SubprocessState.Current,
            progress.For(2).StateOf(PhaseSubprocess.Phase2RecordsBatch));
    }

    [Fact]
    public async Task Declining_the_confirmation_leaves_the_confirmation_subprocess_pending()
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

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        RunProgress progress = fixture.Execution.RunProgress;

        Assert.Equal(2, progress.For(2).ClosedCount);
        Assert.Equal(
            SubprocessState.Current,
            progress.For(2).StateOf(PhaseSubprocess.Phase2ConfirmsWrite));
        Assert.DoesNotContain(PhaseSubprocess.Phase2ReplacesWorkbook, Closed(progress));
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
