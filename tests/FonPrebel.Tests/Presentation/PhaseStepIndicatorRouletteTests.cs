using System.IO;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// §2.25.5: la ruleta va debajo del anillo, dentro de la misma plantilla de fase, y se alimenta de los tres
/// textos del ítem. La prueba lee el XAML como texto, como la del anillo, para que el cableado quede fijado.
/// </summary>
public sealed class PhaseStepIndicatorRouletteTests
{
    private const string IndicatorPath = "src/FonPrebel/Presentation/Views/Shared/PhaseStepIndicator.xaml";

    [Fact]
    public void The_roulette_sits_under_the_ring_inside_the_phase_item_template()
    {
        string xaml = ReadIndicator();

        int templateStart = xaml.IndexOf("<DataTemplate>", StringComparison.Ordinal);
        int templateEnd = xaml.IndexOf("</DataTemplate>", StringComparison.Ordinal);
        int ring = xaml.IndexOf("<shared:SegmentedRing", StringComparison.Ordinal);
        int roulette = xaml.IndexOf("<shared:StepRoulette", StringComparison.Ordinal);

        Assert.True(templateStart >= 0, "Falta la plantilla del ítem de fase.");
        Assert.True(templateEnd > templateStart, "La plantilla del ítem de fase quedó cerrada antes de abrirse.");
        Assert.InRange(roulette, templateStart, templateEnd);
        Assert.True(roulette > ring, "La ruleta va debajo del anillo.");
    }

    [Fact]
    public void The_three_texts_of_the_item_are_bound_to_the_roulette()
    {
        string xaml = ReadIndicator();

        Assert.Contains("CurrentStepText=\"{Binding CurrentStepText}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("PreviousStepText=\"{Binding PreviousStepText}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("NextStepText=\"{Binding NextStepText}\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void The_phase_name_and_the_status_label_keep_their_place_below_the_ring()
    {
        string xaml = ReadIndicator();

        int roulette = xaml.IndexOf("<shared:StepRoulette", StringComparison.Ordinal);
        int label = xaml.IndexOf("Text=\"{Binding Label}\"", StringComparison.Ordinal);
        int status = xaml.IndexOf("Text=\"{Binding StatusLabel}\"", StringComparison.Ordinal);

        Assert.True(label > roulette, "El nombre de la fase sigue debajo de la ruleta.");
        Assert.True(status > label, "La etiqueta de estado sigue debajo del nombre.");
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
