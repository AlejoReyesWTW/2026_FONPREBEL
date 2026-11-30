using System.ComponentModel;
using FonPrebel.Application.Execution;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Tests.Presentation.Execution;

/// <summary>
/// S64: la barra general mide subprocesos cerrados sobre los 25 de la corrida; nunca vuelve a empezar y sólo
/// llega al 100 cuando el último subproceso de la última fase se cierra.
/// </summary>
public sealed class RunProgressTests
{
    [Fact]
    public void The_general_progress_starts_empty_and_lists_the_five_phases_in_order()
    {
        RunProgress progress = new();

        Assert.Equal(5, progress.Phases.Count);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, progress.Phases.Select(phase => phase.Phase));
        Assert.Equal(0, progress.ClosedCount);
        Assert.Equal(25, progress.Total);
        Assert.Equal(0d, progress.Fraction);
        Assert.Equal(0, progress.Percent);
        Assert.Equal("0", progress.PercentText);
        Assert.Empty(progress.OmittedPhases);
        Assert.Same(progress.Phases[1], progress.For(2));
    }

    [Fact]
    public void The_general_percentage_is_the_closed_subprocesses_over_the_twenty_five()
    {
        RunProgress progress = new();

        progress.For(1).MarkClosed(PhaseSubprocess.Phase1ReadsBase);
        progress.For(1).MarkClosed(PhaseSubprocess.Phase1ReadsPlanilla);
        progress.For(1).MarkClosed(PhaseSubprocess.Phase1CountsRows);
        progress.For(2).MarkClosed(PhaseSubprocess.Phase2BuildsIndex);
        progress.For(3).MarkClosed(PhaseSubprocess.Phase3ChecksOutputFolder);
        progress.For(4).MarkClosed(PhaseSubprocess.Phase4PreparesMailingList);

        Assert.Equal(6, progress.ClosedCount);
        Assert.Equal(24, progress.Percent);
        Assert.Equal("24", progress.PercentText);
        Assert.Equal(0.24, progress.Fraction, 10);
        Assert.Equal(3, progress.For(1).ClosedCount);
        Assert.Equal(1, progress.For(2).ClosedCount);
    }

    [Fact]
    public void The_general_percentage_never_goes_back_when_phases_close_out_of_order()
    {
        RunProgress progress = new();
        List<int> percentages = [];
        progress.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RunProgress.Percent))
            {
                percentages.Add(progress.Percent);
            }
        };

        foreach (PhaseSubprocessInfo step in SubprocessCatalog.ForPhase(5))
        {
            progress.For(5).MarkClosed(step.Id);
        }

        foreach (PhaseSubprocessInfo step in SubprocessCatalog.ForPhase(1))
        {
            progress.For(1).MarkClosed(step.Id);
        }

        Assert.NotEmpty(percentages);
        Assert.Equal(percentages.Order(), percentages);
        Assert.Equal(32, progress.Percent);
    }

    [Fact]
    public void An_omitted_phase_closes_all_its_parts_at_once_and_the_general_progress_counts_them()
    {
        RunProgress progress = new();
        List<string?> raised = [];
        progress.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        progress.MarkPhaseOmitted(3);

        Assert.Equal(5, progress.For(3).ClosedCount);
        Assert.Equal(5, progress.For(3).OmittedCount);
        Assert.Equal(100, progress.For(3).Percent);
        Assert.Contains(3, progress.OmittedPhases);
        Assert.Equal(5, progress.ClosedCount);
        Assert.Equal(20, progress.Percent);
        Assert.Contains(nameof(RunProgress.ClosedCount), raised);
        Assert.Contains(nameof(RunProgress.Percent), raised);
        Assert.Contains(nameof(RunProgress.OmittedPhases), raised);
    }

    [Fact]
    public void One_hundred_is_only_reached_when_every_phase_is_closed_or_omitted()
    {
        RunProgress progress = new();

        progress.MarkPhaseOmitted(3);
        progress.MarkPhaseOmitted(4);
        progress.MarkPhaseOmitted(5);

        foreach (PhaseSubprocessInfo step in SubprocessCatalog.ForPhase(1))
        {
            progress.For(1).MarkClosed(step.Id);
        }

        for (int part = 0; part < 7; part++)
        {
            progress.For(2).MarkClosed(SubprocessCatalog.ForPhase(2)[part].Id);
        }

        Assert.Equal(24, progress.ClosedCount);
        Assert.Equal(96, progress.Percent);
        Assert.NotEqual(100, progress.Percent);

        progress.For(2).MarkClosed(PhaseSubprocess.Phase2RecordsBatch);

        Assert.Equal(25, progress.ClosedCount);
        Assert.Equal(100, progress.Percent);
        Assert.Equal("100", progress.PercentText);
    }

    [Fact]
    public void A_phase_outside_the_five_is_rejected()
    {
        RunProgress progress = new();

        Assert.Throws<ArgumentOutOfRangeException>(() => progress.For(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => progress.For(6));
        Assert.Throws<ArgumentOutOfRangeException>(() => progress.MarkPhaseOmitted(6));
    }
}
