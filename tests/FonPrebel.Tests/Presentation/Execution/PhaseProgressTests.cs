using System.ComponentModel;
using FonPrebel.Application.Execution;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Tests.Presentation.Execution;

/// <summary>
/// S64: el avance de una fase es la fracción de sus subprocesos cerrados, y sólo toma valores alcanzables
/// con partes enteras del anillo (5/8/5/4/3).
/// </summary>
public sealed class PhaseProgressTests
{
    [Fact]
    public void A_phase_starts_with_nothing_closed_and_its_first_subprocess_current()
    {
        PhaseProgress phase = new(4);

        Assert.Equal(4, phase.Phase);
        Assert.Equal(4, phase.Total);
        Assert.Equal(0, phase.ClosedCount);
        Assert.Equal(0d, phase.Fraction);
        Assert.Equal(0, phase.Percent);
        Assert.Equal("0", phase.PercentText);
        Assert.Equal(PhaseSubprocess.Phase4PreparesMailingList, phase.Current);
        Assert.Null(phase.Previous);
        Assert.Equal(PhaseSubprocess.Phase4SendsEmails, phase.Next);
        Assert.Equal(SubprocessState.Current, phase.StateOf(PhaseSubprocess.Phase4PreparesMailingList));
        Assert.Equal(SubprocessState.Pending, phase.StateOf(PhaseSubprocess.Phase4SendsEmails));
    }

    [Fact]
    public void Closing_one_part_moves_the_percentage_to_the_exact_value_of_that_part()
    {
        PhaseProgress four = new(4);
        PhaseProgress five = new(1);
        PhaseProgress eight = new(2);

        four.MarkClosed(PhaseSubprocess.Phase4PreparesMailingList);
        five.MarkClosed(PhaseSubprocess.Phase1ReadsBase);
        eight.MarkClosed(PhaseSubprocess.Phase2BuildsIndex);

        Assert.Equal(25, four.Percent);
        Assert.Equal("25", four.PercentText);
        Assert.Equal(0.25, four.Fraction, 10);

        Assert.Equal(20, five.Percent);
        Assert.Equal("20", five.PercentText);

        // 1 de 8 es 12,5: el texto conserva el decimal y el entero se redondea al más cercano.
        Assert.Equal("12,5", eight.PercentText);
        Assert.Equal(13, eight.Percent);
    }

    [Fact]
    public void Closing_every_part_reaches_one_hundred_and_leaves_no_current_subprocess()
    {
        PhaseProgress phase = new(5);

        phase.MarkClosed(PhaseSubprocess.Phase5BuildsReportTables);
        phase.MarkClosed(PhaseSubprocess.Phase5WritesReport);

        Assert.Equal(67, phase.Percent);
        Assert.Equal(PhaseSubprocess.Phase5ClosesBatch, phase.Current);

        phase.MarkClosed(PhaseSubprocess.Phase5ClosesBatch);

        Assert.Equal(3, phase.ClosedCount);
        Assert.Equal(100, phase.Percent);
        Assert.Equal("100", phase.PercentText);
        Assert.Equal(1d, phase.Fraction, 10);
        Assert.Null(phase.Current);
        Assert.Null(phase.Previous);
        Assert.Null(phase.Next);
    }

    [Fact]
    public void Closing_the_same_part_twice_neither_counts_nor_notifies_twice()
    {
        PhaseProgress phase = new(3);
        List<string?> raised = [];
        phase.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        phase.MarkClosed(PhaseSubprocess.Phase3ChecksOutputFolder);
        int afterFirstClose = raised.Count(name => name == nameof(PhaseProgress.ClosedCount));

        phase.MarkClosed(PhaseSubprocess.Phase3ChecksOutputFolder);

        Assert.Equal(1, phase.ClosedCount);
        Assert.Equal(afterFirstClose, raised.Count(name => name == nameof(PhaseProgress.ClosedCount)));
        Assert.Equal(1, afterFirstClose);
    }

    [Fact]
    public void A_failure_is_registered_without_counting_as_closed_and_without_touching_the_count()
    {
        PhaseProgress phase = new(3);
        List<string?> raised = [];
        phase.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        phase.MarkFailed(PhaseSubprocess.Phase3GeneratesPdfs);

        Assert.Equal(0, phase.ClosedCount);
        Assert.Equal(SubprocessState.Failed, phase.StateOf(PhaseSubprocess.Phase3GeneratesPdfs));
        Assert.Contains(PhaseSubprocess.Phase3GeneratesPdfs, phase.Failed);
        Assert.Contains(nameof(PhaseProgress.Failed), raised);
        Assert.DoesNotContain(nameof(PhaseProgress.ClosedCount), raised);
        Assert.DoesNotContain(nameof(PhaseProgress.Percent), raised);
    }

    [Fact]
    public void Closing_a_failed_part_counts_it_and_clears_it_from_the_failures()
    {
        PhaseProgress phase = new(3);

        phase.MarkFailed(PhaseSubprocess.Phase3ProtectsPdfs);
        phase.MarkClosed(PhaseSubprocess.Phase3ProtectsPdfs);

        Assert.Equal(1, phase.ClosedCount);
        Assert.Equal(SubprocessState.Closed, phase.StateOf(PhaseSubprocess.Phase3ProtectsPdfs));
        Assert.DoesNotContain(PhaseSubprocess.Phase3ProtectsPdfs, phase.Failed);
    }

    [Fact]
    public void A_subprocess_of_another_phase_is_rejected()
    {
        PhaseProgress phase = new(1);

        Assert.Throws<ArgumentException>(() => phase.MarkClosed(PhaseSubprocess.Phase2BuildsIndex));
        Assert.Throws<ArgumentException>(() => phase.MarkFailed(PhaseSubprocess.Phase3GeneratesPdfs));
        Assert.Equal(0, phase.ClosedCount);
    }

    [Fact]
    public void Current_walks_the_parts_in_order_and_the_ends_have_no_neighbour()
    {
        PhaseProgress phase = new(5);

        Assert.Equal(PhaseSubprocess.Phase5BuildsReportTables, phase.Current);
        Assert.Null(phase.Previous);
        Assert.Equal(PhaseSubprocess.Phase5WritesReport, phase.Next);

        phase.MarkClosed(PhaseSubprocess.Phase5BuildsReportTables);

        Assert.Equal(PhaseSubprocess.Phase5WritesReport, phase.Current);
        Assert.Equal(PhaseSubprocess.Phase5BuildsReportTables, phase.Previous);
        Assert.Equal(PhaseSubprocess.Phase5ClosesBatch, phase.Next);

        phase.MarkClosed(PhaseSubprocess.Phase5WritesReport);

        Assert.Equal(PhaseSubprocess.Phase5ClosesBatch, phase.Current);
        Assert.Equal(PhaseSubprocess.Phase5WritesReport, phase.Previous);
        Assert.Null(phase.Next);
    }

    [Fact]
    public void Closing_a_part_announces_the_members_that_changed()
    {
        PhaseProgress phase = new(4);
        List<string?> raised = [];
        phase.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        phase.MarkClosed(PhaseSubprocess.Phase4PreparesMailingList);

        Assert.Contains(nameof(PhaseProgress.ClosedCount), raised);
        Assert.Contains(nameof(PhaseProgress.Fraction), raised);
        Assert.Contains(nameof(PhaseProgress.Percent), raised);
        Assert.Contains(nameof(PhaseProgress.PercentText), raised);
        Assert.Contains(nameof(PhaseProgress.Current), raised);
        Assert.Contains(nameof(PhaseProgress.Next), raised);
        Assert.DoesNotContain(nameof(PhaseProgress.Phase), raised);
        Assert.DoesNotContain(nameof(PhaseProgress.Total), raised);
    }
}
