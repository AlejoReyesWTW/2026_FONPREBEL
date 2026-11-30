using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Execution;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// S64 y §2.25: el anillo de una fase se alimenta del avance vivo de esa fase, no de una copia. El ítem toma
/// una sola vez el <see cref="PhaseProgress"/> de A74 y delega en él las partes, el porcentaje y el paso en
/// curso, así que la animación continúa en lugar de reiniciarse en cada refresco.
/// </summary>
public sealed class ExecutionPhaseItemProgressTests
{
    [Fact]
    public void The_item_keeps_the_live_progress_of_its_phase()
    {
        PhaseProgress progress = new(2);

        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(2, snapshot: null, progress);

        Assert.Same(progress, item.Progress);
        Assert.Equal(8, item.Total);
        Assert.Equal(0, item.ClosedCount);
        Assert.Equal(0, item.OmittedCount);
        Assert.False(item.IsFailed);
        Assert.Equal("0", item.PercentText);
        Assert.Equal(PhaseSubprocess.Phase2BuildsIndex, item.Current);
        Assert.Null(item.Previous);
        Assert.Equal(PhaseSubprocess.Phase2SetsAsideInconsistencies, item.Next);
    }

    [Fact]
    public void Closing_a_part_moves_the_ring_without_rebuilding_the_item()
    {
        PhaseProgress progress = new(2);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(2, snapshot: null, progress);

        progress.MarkClosed(PhaseSubprocess.Phase2BuildsIndex);

        Assert.Equal(1, item.ClosedCount);
        Assert.Equal("12,5", item.PercentText);
        Assert.Equal(PhaseSubprocess.Phase2SetsAsideInconsistencies, item.Current);
    }

    [Fact]
    public void The_item_announces_each_delegated_value_that_changed()
    {
        PhaseProgress progress = new(1);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(1, snapshot: null, progress);
        List<string> announced = [];
        item.PropertyChanged += (_, args) => announced.Add(args.PropertyName ?? string.Empty);

        progress.MarkClosed(PhaseSubprocess.Phase1ReadsBase);

        Assert.Contains(nameof(ExecutionPhaseItem.ClosedCount), announced);
        Assert.Contains(nameof(ExecutionPhaseItem.PercentText), announced);
        Assert.Contains(nameof(ExecutionPhaseItem.Current), announced);
        Assert.Contains(nameof(ExecutionPhaseItem.Next), announced);
    }

    [Fact]
    public void A_failed_part_turns_the_ring_red_through_the_item()
    {
        PhaseProgress progress = new(2);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(2, snapshot: null, progress);
        List<string> announced = [];
        item.PropertyChanged += (_, args) => announced.Add(args.PropertyName ?? string.Empty);

        progress.MarkFailed(PhaseSubprocess.Phase2WritesValues);

        Assert.True(item.IsFailed);
        Assert.Contains(nameof(ExecutionPhaseItem.IsFailed), announced);
    }

    [Fact]
    public void The_persisted_view_of_the_phase_keeps_its_meaning_next_to_the_live_ring()
    {
        PhaseProgress progress = new(2);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(
            2,
            new PhaseSnapshot(2, PhaseStatus.COMPLETADA, ProcessedCount: 4, TotalCount: 8),
            progress);

        Assert.True(item.HasKnownTotal);
        Assert.Equal(50d, item.ProgressValue);
        Assert.Contains("50", item.PercentageText, StringComparison.Ordinal);
        Assert.Contains("4 de 8", item.CountText, StringComparison.Ordinal);
        Assert.Equal("Completada", item.StatusLabel);
        Assert.Equal(0, item.ClosedCount);
    }

    [Fact]
    public void A_browser_without_a_batch_keeps_the_empty_shape_of_every_phase()
    {
        ExecutionPhaseItem item = ExecutionPhaseItem.WithoutBatch(2);

        Assert.False(item.HasKnownTotal);
        Assert.Equal("—", item.PercentageText);
        Assert.Contains("Fase 2", item.Label, StringComparison.Ordinal);
        Assert.Equal(8, item.Total);
    }
}
