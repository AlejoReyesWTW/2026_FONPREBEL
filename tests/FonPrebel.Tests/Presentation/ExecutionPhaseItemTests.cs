using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// Las cinco fases de la pantalla Ejecución (ficha V1, §2.18): el ítem conserva el nombre y el punto de estado
/// de su fase, y el avance que se pinta sale del anillo (§2.25), no de una barra aparte.
/// </summary>
public sealed class ExecutionPhaseItemTests
{
    [Fact]
    public void Without_a_batch_every_phase_reads_as_empty()
    {
        ExecutionPhaseItem item = ExecutionPhaseItem.WithoutBatch(2);

        Assert.Contains("Fase 2", item.Label, StringComparison.Ordinal);
        Assert.Equal("Sin lote", item.StatusLabel);
        Assert.False(item.ShowsSpinner);
    }

    [Fact]
    public void A_running_phase_shows_the_activity_ring_and_hides_the_number()
    {
        ExecutionPhaseItem running = ExecutionPhaseItem.ForPhase(
            1,
            new PhaseSnapshot(1, PhaseStatus.EN_EJECUCION, ProcessedCount: 0, TotalCount: 10));
        ExecutionPhaseItem finished = ExecutionPhaseItem.ForPhase(
            1,
            new PhaseSnapshot(1, PhaseStatus.COMPLETADA, ProcessedCount: 10, TotalCount: 10));

        Assert.True(running.ShowsSpinner);
        Assert.False(running.ShowsNumber);
        Assert.False(finished.ShowsSpinner);
        Assert.True(finished.ShowsNumber);
    }
}
