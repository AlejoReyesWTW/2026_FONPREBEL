using FonPrebel.Application.Execution;
using FonPrebel.Presentation.ViewModels.Execution;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// §2.25.5: la ruleta muestra tres pasos con su nombre, tomados del catálogo del §2.25.1 a través del avance
/// vivo de la fase. La vista no convierte enums ni compone nombres: recibe los tres textos listos.
/// </summary>
public sealed class ExecutionPhaseItemStepTextTests
{
    private static readonly IReadOnlyList<PhaseSubprocessInfo> Phase1 = SubprocessCatalog.ForPhase(1);

    private static readonly IReadOnlyList<PhaseSubprocessInfo> Phase2 = SubprocessCatalog.ForPhase(2);

    [Fact]
    public void The_first_step_of_a_phase_has_nothing_above_it()
    {
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(2, snapshot: null);

        Assert.Equal(Phase2[0].Name, item.CurrentStepText);
        Assert.Equal(string.Empty, item.PreviousStepText);
        Assert.Equal(Phase2[1].Name, item.NextStepText);
    }

    [Fact]
    public void A_step_in_the_middle_shows_its_previous_and_its_next_by_their_catalog_names()
    {
        PhaseProgress progress = new(2);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(2, snapshot: null, progress);

        progress.MarkClosed(Phase2[0].Id);

        Assert.Equal(Phase2[0].Name, item.PreviousStepText);
        Assert.Equal(Phase2[1].Name, item.CurrentStepText);
        Assert.Equal(Phase2[2].Name, item.NextStepText);
    }

    [Fact]
    public void The_last_step_of_a_phase_has_nothing_below_it_and_does_not_wrap_around()
    {
        PhaseProgress progress = new(1);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(1, snapshot: null, progress);

        foreach (PhaseSubprocessInfo step in Phase1.Take(Phase1.Count - 1))
        {
            progress.MarkClosed(step.Id);
        }

        Assert.Equal(Phase1[^2].Name, item.PreviousStepText);
        Assert.Equal(Phase1[^1].Name, item.CurrentStepText);
        Assert.Equal(string.Empty, item.NextStepText);
    }

    [Fact]
    public void An_omitted_phase_says_so_in_the_centre_instead_of_simulating_steps()
    {
        PhaseProgress progress = new(3);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(3, snapshot: null, progress);

        progress.MarkOmitted();

        Assert.Equal("Omitida", item.CurrentStepText);
        Assert.Equal(string.Empty, item.PreviousStepText);
        Assert.Equal(string.Empty, item.NextStepText);
    }

    [Fact]
    public void The_three_texts_are_announced_when_the_phase_moves_on_to_the_next_step()
    {
        PhaseProgress progress = new(2);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(2, snapshot: null, progress);
        List<string> announced = [];
        item.PropertyChanged += (_, args) => announced.Add(args.PropertyName ?? string.Empty);

        progress.MarkClosed(Phase2[0].Id);

        Assert.Contains(nameof(ExecutionPhaseItem.CurrentStepText), announced);
        Assert.Contains(nameof(ExecutionPhaseItem.PreviousStepText), announced);
        Assert.Contains(nameof(ExecutionPhaseItem.NextStepText), announced);
    }

    [Fact]
    public void A_change_that_does_not_move_the_roulette_announces_no_step_text()
    {
        PhaseProgress progress = new(2);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(2, snapshot: null, progress);
        List<string> announced = [];
        item.PropertyChanged += (_, args) => announced.Add(args.PropertyName ?? string.Empty);

        progress.MarkFailed(PhaseSubprocess.Phase2WritesValues);

        Assert.DoesNotContain(nameof(ExecutionPhaseItem.CurrentStepText), announced);
        Assert.DoesNotContain(nameof(ExecutionPhaseItem.PreviousStepText), announced);
        Assert.DoesNotContain(nameof(ExecutionPhaseItem.NextStepText), announced);
    }
}
