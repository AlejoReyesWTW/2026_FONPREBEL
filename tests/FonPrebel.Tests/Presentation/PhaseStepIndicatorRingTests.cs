using System.IO;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// §2.25.2: el indicador de fase deja de ser una bolita y pasa a ser un anillo segmentado. La prueba lee el
/// XAML como texto, sin hilo de interfaz, para que el enlace quede pinneado: si alguien vuelve al círculo
/// liso o cambia el origen de las partes, se entera acá.
/// </summary>
public sealed class PhaseStepIndicatorRingTests
{
    private const string IndicatorPath = "src/FonPrebel/Presentation/Views/Shared/PhaseStepIndicator.xaml";

    [Fact]
    public void The_indicator_draws_a_segmented_ring_and_no_longer_the_plain_circle()
    {
        string xaml = ReadIndicator();

        Assert.Contains("SegmentedRing", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("<Ellipse", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void The_parts_come_from_the_phase_total_and_the_closed_parts_from_its_closed_count()
    {
        string xaml = ReadIndicator();

        Assert.Contains("SegmentCount=\"{Binding Total}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ClosedCount=\"{Binding ClosedCount}\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void The_ring_also_reads_the_omitted_parts_and_the_failed_state_of_its_phase()
    {
        string xaml = ReadIndicator();

        Assert.Contains("OmittedCount=\"{Binding OmittedCount}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Failed=\"{Binding IsFailed}\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void The_percentage_of_the_centre_follows_the_fill_in_the_ramp_colour()
    {
        string xaml = ReadIndicator();

        Assert.Contains("AnimatedPercentText", xaml, StringComparison.Ordinal);
        Assert.Contains("ProgressBrush", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void The_turning_ring_of_the_running_phase_stays_as_it_is_today()
    {
        string xaml = ReadIndicator();

        Assert.Contains("<ui:ProgressRing", xaml, StringComparison.Ordinal);
        Assert.Contains("IsIndeterminate=\"True\"", xaml, StringComparison.Ordinal);
    }

    private static string ReadIndicator() => File.ReadAllText(Path.Combine(Root(), IndicatorPath));

    private static string Root()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FonPrebel.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }
}
