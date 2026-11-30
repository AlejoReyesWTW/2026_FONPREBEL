using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// §2.25.5 / A93: la tarjeta del detalle se alimenta del ítem de la fase. Cada subproceso de la fase es una
/// fila, en el orden del catálogo del §2.25.1, con su nombre completo, su estado y su porcentaje. Un subproceso
/// es atómico, así que el porcentaje de una fila es 0 % o 100 % y nunca un medio paso.
/// </summary>
public sealed class PhaseStepsCardTests
{
    private static readonly IReadOnlyList<PhaseSubprocessInfo> Phase1 = SubprocessCatalog.ForPhase(1);

    private static readonly IReadOnlyList<PhaseSubprocessInfo> Phase2 = SubprocessCatalog.ForPhase(2);

    private static readonly IReadOnlyList<PhaseSubprocessInfo> Phase3 = SubprocessCatalog.ForPhase(3);

    [Fact]
    public void The_card_lists_every_subprocess_of_the_phase_in_catalogue_order_with_its_catalogue_name()
    {
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(2, snapshot: null);

        Assert.Equal(Phase2.Count, item.Steps.Count);
        Assert.Equal(Phase2.Select(step => step.Name), item.Steps.Select(row => row.Name));

        // El nombre viaja entero: la tarjeta no compone ni recorta ninguno de los 25 del catálogo.
        Assert.All(item.Steps, row => Assert.DoesNotContain("…", row.Name, StringComparison.Ordinal));
    }

    [Fact]
    public void The_percentage_of_a_row_is_zero_or_one_hundred_and_matches_its_bar()
    {
        PhaseProgress progress = new(3);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(3, snapshot: null, progress);

        progress.MarkClosed(Phase3[0].Id);

        Assert.Equal(Phase3.Count, item.Steps.Count);

        Assert.All(item.Steps, row =>
        {
            Assert.Equal(row.IsBarFull ? 100 : 0, row.Percent);
            Assert.Equal(row.IsBarFull ? "100 %" : "0 %", row.PercentText);
        });
    }

    [Fact]
    public void A_phase_with_three_of_five_closed_lists_five_rows_with_three_full_and_two_empty()
    {
        PhaseProgress progress = new(1);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(1, snapshot: null, progress);

        foreach (PhaseSubprocessInfo step in Phase1.Take(3))
        {
            progress.MarkClosed(step.Id);
        }

        Assert.Equal(5, item.Steps.Count);
        Assert.Equal(3, item.Steps.Count(row => row.Percent == 100));
        Assert.Equal(2, item.Steps.Count(row => row.Percent == 0));
        Assert.Equal(3, item.Steps.Count(row => row.IsBarFull));

        // El porcentaje de la fase sigue siendo la regla de tres de los cerrados sobre el total: 3 de 5 = 60.
        Assert.Equal("60", item.PercentText);
        Assert.Equal(60, item.Progress.Percent);
    }

    [Fact]
    public void The_five_states_of_a_row_read_apart()
    {
        PhaseProgress progress = new(2);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(
            2,
            new PhaseSnapshot(2, PhaseStatus.EN_EJECUCION, ProcessedCount: 1, TotalCount: 8),
            progress);

        progress.MarkClosed(Phase2[0].Id);
        progress.MarkFailed(Phase2[3].Id);

        PhaseStepRow closed = item.Steps[0];
        PhaseStepRow running = item.Steps[1];
        PhaseStepRow pending = item.Steps[2];
        PhaseStepRow failed = item.Steps[3];

        // Cerrado: barra llena en el color de la rampa.
        Assert.Equal(PhaseStepState.Closed, closed.State);
        Assert.True(closed.IsBarFull);
        Assert.False(closed.ShowsProgressMark);
        Assert.Equal(ExecutionLabels.ProgressColor(1).ToString(), closed.BarColor);

        // En curso: barra vacía y la marca de en curso.
        Assert.Equal(PhaseStepState.InProgress, running.State);
        Assert.False(running.IsBarFull);
        Assert.True(running.ShowsProgressMark);
        Assert.Equal(ExecutionLabels.ProgressColor(0).ToString(), running.BarColor);

        // Fallido: barra vacía en el rojo de error, sin marca de en curso.
        Assert.Equal(PhaseStepState.Failed, failed.State);
        Assert.False(failed.IsBarFull);
        Assert.False(failed.ShowsProgressMark);
        Assert.Equal(ExecutionLabels.FailedRingColor.ToString(), failed.BarColor);

        // Pendiente: barra vacía en gris.
        Assert.Equal(PhaseStepState.Pending, pending.State);
        Assert.False(pending.IsBarFull);
        Assert.False(pending.ShowsProgressMark);
        Assert.Equal(ExecutionLabels.ProgressColor(0).ToString(), pending.BarColor);

        Assert.Equal("Cerrado", closed.StateLabel);
        Assert.Equal("En curso", running.StateLabel);
        Assert.Equal("Fallido", failed.StateLabel);
        Assert.Equal("Pendiente", pending.StateLabel);
    }

    [Fact]
    public void A_phase_closed_by_omission_lists_its_rows_omitted_full_and_in_amber()
    {
        PhaseProgress progress = new(3);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(3, snapshot: null, progress);

        progress.MarkOmitted();

        Assert.Equal(Phase3.Count, item.Steps.Count);
        Assert.All(item.Steps, row =>
        {
            Assert.Equal(PhaseStepState.Omitted, row.State);
            Assert.Equal("Omitido", row.StateLabel);
            Assert.True(row.IsBarFull);
            Assert.Equal(100, row.Percent);
            Assert.False(row.ShowsProgressMark);
            Assert.Equal(ExecutionLabels.OmittedRingColor.ToString(), row.BarColor);
        });
    }

    [Fact]
    public void Closing_a_step_announces_the_list_of_the_card()
    {
        PhaseProgress progress = new(2);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(2, snapshot: null, progress);
        List<string> announced = [];
        item.PropertyChanged += (_, args) => announced.Add(args.PropertyName ?? string.Empty);

        progress.MarkClosed(Phase2[0].Id);

        Assert.Contains(nameof(ExecutionPhaseItem.Steps), announced);
    }

    [Fact]
    public void A_phase_without_a_batch_still_lists_its_steps_as_pending()
    {
        ExecutionPhaseItem item = ExecutionPhaseItem.WithoutBatch(3);

        Assert.Equal(Phase3.Count, item.Steps.Count);
        Assert.All(item.Steps, row => Assert.Equal(PhaseStepState.Pending, row.State));
    }

    [Fact]
    public void The_card_of_a_phase_opens_and_closes_from_its_item()
    {
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(1, snapshot: null);
        List<string> announced = [];
        item.PropertyChanged += (_, args) => announced.Add(args.PropertyName ?? string.Empty);

        Assert.False(item.IsCardOpen);

        item.IsCardOpen = true;

        Assert.True(item.IsCardOpen);
        Assert.Contains(nameof(ExecutionPhaseItem.IsCardOpen), announced);

        item.IsCardOpen = false;

        Assert.False(item.IsCardOpen);
    }
}
