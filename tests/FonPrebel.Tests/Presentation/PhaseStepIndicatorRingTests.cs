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
    public void The_slot_of_the_ring_holds_the_sixty_four_pixel_diameter()
    {
        string xaml = ReadIndicator();

        int ring = xaml.IndexOf("<shared:SegmentedRing", StringComparison.Ordinal);
        int slot = xaml.LastIndexOf("<Grid", ring, StringComparison.Ordinal);

        Assert.True(ring >= 0 && slot >= 0, "El anillo quedó fuera de su contenedor.");

        string container = xaml[slot..ring];

        Assert.Contains("Width=\"64\"", container, StringComparison.Ordinal);
        Assert.Contains("Height=\"64\"", container, StringComparison.Ordinal);
    }

    [Fact]
    public void The_percentage_of_the_centre_grows_with_the_new_diameter()
    {
        string xaml = ReadIndicator();

        int percentage = xaml.IndexOf("AnimatedPercentText", StringComparison.Ordinal);
        int fontSize = xaml.IndexOf("FontSize=\"15\"", StringComparison.Ordinal);

        Assert.True(percentage >= 0, "El porcentaje del centro no está enlazado al anillo.");
        Assert.True(
            fontSize > percentage,
            "El porcentaje del centro conserva el tamaño viejo y se pierde dentro del anillo de 64 px.");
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
