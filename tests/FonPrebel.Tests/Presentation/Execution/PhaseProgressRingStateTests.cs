using FonPrebel.Application.Execution;
using FonPrebel.Presentation.ViewModels.Execution;

namespace Fonprebel.Tests.Presentation.Execution;

/// <summary>
/// §2.25.3 y §2.25.6: el anillo necesita dos datos que el modelo de A74 todavía no publicaba —si la fase está
/// en problemas y cuántas partes se cerraron por omisión—, y los avisa como cualquier otro miembro.
/// </summary>
public sealed class PhaseProgressRingStateTests
{
    [Fact]
    public void A_phase_is_not_in_trouble_until_a_part_fails()
    {
        PhaseProgress phase = new(3);

        Assert.False(phase.IsFailed);

        phase.MarkFailed(PhaseSubprocess.Phase3GeneratesPdfs);

        Assert.True(phase.IsFailed);
        Assert.Equal(0, phase.ClosedCount);
    }

    [Fact]
    public void The_failed_state_is_announced_once_and_cleared_when_the_part_closes()
    {
        PhaseProgress phase = new(3);
        List<string?> announced = [];
        phase.PropertyChanged += (_, args) => announced.Add(args.PropertyName);

        phase.MarkFailed(PhaseSubprocess.Phase3GeneratesPdfs);
        phase.MarkFailed(PhaseSubprocess.Phase3GeneratesPdfs);
        Assert.Equal(1, announced.Count(name => name == nameof(PhaseProgress.IsFailed)));

        announced.Clear();
        phase.MarkClosed(PhaseSubprocess.Phase3GeneratesPdfs);

        Assert.False(phase.IsFailed);
        Assert.Contains(nameof(PhaseProgress.IsFailed), announced);
    }

    [Fact]
    public void A_phase_starts_with_no_omitted_part()
    {
        PhaseProgress phase = new(5);

        Assert.Equal(0, phase.OmittedCount);
    }

    [Fact]
    public void The_omitted_count_is_announced_when_it_changes()
    {
        PhaseProgress phase = new(5);
        List<string?> announced = [];
        phase.PropertyChanged += (_, args) => announced.Add(args.PropertyName);

        phase.OmittedCount = 3;
        phase.OmittedCount = 3;

        Assert.Equal(3, phase.OmittedCount);
        Assert.Equal(1, announced.Count(name => name == nameof(PhaseProgress.OmittedCount)));
    }
}
