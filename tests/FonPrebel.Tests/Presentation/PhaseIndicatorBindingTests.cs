using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using FonPrebel.Application.Execution;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views.Shared;
using FonPrebel.Tests.Presentation;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// §2.25.2: además del texto del XAML, la prueba arma el indicador de verdad y comprueba que cada anillo quedó
/// enlazado al avance de SU fase. Un nombre de propiedad mal escrito en el XAML no rompe la compilación y sólo
/// se ve como una parte que nunca se llena; acá se ve como un fallo.
/// </summary>
public sealed class PhaseIndicatorBindingTests
{
    [Fact]
    public void The_ring_of_a_phase_takes_its_parts_and_its_closed_parts_from_that_phase()
    {
        StaTest.Run(() =>
        {
            PhaseProgress progress = new(2);
            progress.MarkClosed(PhaseSubprocess.Phase2BuildsIndex);

            SegmentedRing ring = Realize(progress).Ring;

            Assert.Equal(8, ring.SegmentCount);
            Assert.Equal(1, ring.ClosedCount);
            Assert.Equal(0, ring.OmittedCount);
            Assert.False(ring.Failed);
            Assert.Equal(nameof(ExecutionPhaseItem.Total), Path(ring, SegmentedRing.SegmentCountProperty));
            Assert.Equal(nameof(ExecutionPhaseItem.ClosedCount), Path(ring, SegmentedRing.ClosedCountProperty));
            Assert.Equal(nameof(ExecutionPhaseItem.OmittedCount), Path(ring, SegmentedRing.OmittedCountProperty));
            Assert.Equal(nameof(ExecutionPhaseItem.IsFailed), Path(ring, SegmentedRing.FailedProperty));
        });
    }

    [Fact]
    public void The_percentage_of_the_centre_and_its_colour_come_from_the_ring_itself()
    {
        StaTest.Run(() =>
        {
            (PhaseStepIndicator indicator, _) = Realize(new PhaseProgress(2));

            List<TextBlock> texts = [];
            Collect(indicator, texts);

            Assert.Contains(
                texts,
                text => Path(text, TextBlock.TextProperty) == nameof(SegmentedRing.AnimatedPercentText));
            Assert.Contains(
                texts,
                text => Path(text, TextBlock.ForegroundProperty) == nameof(SegmentedRing.ProgressBrush));
        });
    }

    [Fact]
    public void The_name_and_the_status_label_of_the_phase_still_hang_below_the_ring()
    {
        StaTest.Run(() =>
        {
            (PhaseStepIndicator indicator, _) = Realize(new PhaseProgress(2));

            List<TextBlock> texts = [];
            Collect(indicator, texts);

            Assert.Contains(texts, text => text.Text == "Fase 2 · Cruce y completado");
            Assert.Contains(texts, text => text.Text == "Pendiente");
        });
    }

    /// <summary>Arma el indicador como lo arma la pantalla y devuelve el anillo ya dibujado de la única fase.</summary>
    private static (PhaseStepIndicator Indicator, SegmentedRing Ring) Realize(PhaseProgress progress)
    {
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(progress.Phase, snapshot: null, progress);
        PhaseStepIndicator indicator = new() { DataContext = new PhasesStub([item]) };

        indicator.Measure(new Size(1180, 760));
        indicator.Arrange(new Rect(0, 0, 1180, 760));
        indicator.UpdateLayout();

        List<SegmentedRing> rings = [];
        Collect(indicator, rings);

        return (indicator, Assert.Single(rings));
    }

    private static string? Path(DependencyObject target, DependencyProperty property) =>
        BindingOperations.GetBinding(target, property)?.Path.Path;

    private static void Collect<T>(DependencyObject? root, List<T> found)
        where T : DependencyObject
    {
        if (root is null)
        {
            return;
        }

        if (root is T match)
        {
            found.Add(match);
        }

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            Collect(VisualTreeHelper.GetChild(root, index), found);
        }
    }

    /// <summary>Lo que el indicador espera del ViewModel: la lista de las cinco fases.</summary>
    public sealed class PhasesStub(IReadOnlyList<ExecutionPhaseItem> phases)
    {
        public IReadOnlyList<ExecutionPhaseItem> Phases { get; } = phases;
    }
}
