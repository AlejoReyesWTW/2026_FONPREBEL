using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FonPrebel.Application.Execution;
using FonPrebel.Presentation.Views.Shared;
using FonPrebel.Tests.Presentation;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// A91: los pasos de la ruleta tienen que poder leerse. Esta prueba mide, con <see cref="FormattedText"/> en un
/// hilo STA, cuántos renglones ocupa cada uno de los 25 nombres del catálogo en el ancho real del tambor y con
/// su tipografía real, y fija las tres propiedades que hacen legible el paso del centro: envuelve, no recorta y
/// tiene el alto de dos renglones.
/// </summary>
/// <remarks>
/// El ancho no se escribe acá: se lee del XAML del indicador, que es el que decide la columna de la fase. Si
/// alguien ensancha o angosta la columna, la medición cambia con ella y la prueba sigue diciendo la verdad.
/// </remarks>
public sealed class StepRouletteLegibilityTests
{
    private const string IndicatorPath = "src/FonPrebel/Presentation/Views/Shared/PhaseStepIndicator.xaml";

    /// <summary>
    /// El ancho de contenido que la tarjeta de fases deja en la ventana de 1180: cinco columnas de fase tienen
    /// que entrar acá, o la quinta se va a la segunda fila y la pantalla pega un salto.
    /// </summary>
    private const double IndicatorContentWidth = 762d;

    private static readonly string[] LongestNames =
    [
        "Deja registrado el resultado de cada jubilado",
        "Cruza los dos archivos y arma el llenado",
    ];

    [Fact]
    public void Every_one_of_the_25_catalogue_names_fits_in_at_most_two_lines()
    {
        (string Name, int Lines)[] measured = StaTest.Run(MeasureCatalogue);

        Assert.Equal(SubprocessCatalog.Total, measured.Length);


        (string Name, int Lines)[] offenders = measured.Where(entry => entry.Lines > 2).ToArray();

        Assert.True(
            offenders.Length == 0,
            "Estos pasos no caben en dos renglones con el ancho y la tipografía del tambor: "
            + string.Join(", ", offenders.Select(entry => $"«{entry.Name}» ({entry.Lines})"))
            + ". Medición completa: "
            + string.Join(", ", measured.Select(entry => $"{entry.Name}={entry.Lines}")));
    }

    [Fact]
    public void The_two_longest_names_of_the_catalogue_need_two_lines_and_no_more()
    {
        (string Name, int Lines)[] measured = StaTest.Run(MeasureCatalogue);

        foreach (string name in LongestNames)
        {
            Assert.Equal(2, measured.Single(entry => entry.Name == name).Lines);
        }
    }

    [Fact]
    public void The_centre_step_wraps_and_never_gets_an_ellipsis_while_the_neighbours_keep_theirs()
    {
        (TextWrapping Previous, TextTrimming PreviousTrimming, TextWrapping Centre, TextTrimming CentreTrimming,
            TextWrapping Next, TextTrimming NextTrimming) labels = StaTest.Run(() =>
            {
                StepRoulette roulette = Settled();

                return (roulette.PreviousLabel.TextWrapping,
                    roulette.PreviousLabel.TextTrimming,
                    roulette.CurrentLabel.TextWrapping,
                    roulette.CurrentLabel.TextTrimming,
                    roulette.NextLabel.TextWrapping,
                    roulette.NextLabel.TextTrimming);
            });

        // El paso que se está haciendo se lee completo: envuelve y no lleva puntos suspensivos.
        Assert.Equal(TextWrapping.Wrap, labels.Centre);
        Assert.Equal(TextTrimming.None, labels.CentreTrimming);

        // Los vecinos siguen siendo decorativos: una sola línea con puntos suspensivos.
        Assert.Equal(TextWrapping.NoWrap, labels.Previous);
        Assert.Equal(TextTrimming.CharacterEllipsis, labels.PreviousTrimming);
        Assert.Equal(TextWrapping.NoWrap, labels.Next);
        Assert.Equal(TextTrimming.CharacterEllipsis, labels.NextTrimming);
    }

    [Fact]
    public void A_row_is_tall_enough_for_two_lines_of_the_centre_font_and_the_drum_follows()
    {
        (double RowHeight, double DrumHeight, double LineHeight, double LongestBlock) measured = StaTest.Run(() =>
        {
            (StepRoulette Roulette, double Width) drum = DrumInItsColumn();
            TextBlock centre = drum.Roulette.CurrentLabel;
            double pixelsPerDip = VisualTreeHelper.GetDpi(centre).PixelsPerDip;

            return (StepRoulette.RowHeight,
                drum.Roulette.Height,
                TextMeasure.LineHeight(centre.FontFamily, centre.FontSize, pixelsPerDip),
                TextMeasure.HeightAt(
                    LongestNames[0], centre.FontFamily, centre.FontSize, drum.Width, pixelsPerDip));
        });

        Assert.True(
            measured.RowHeight >= 2d * measured.LineHeight,
            $"La fila mide {measured.RowHeight} y dos renglones de la fuente del centro miden "
            + $"{2d * measured.LineHeight}.");

        Assert.True(
            measured.RowHeight >= measured.LongestBlock,
            $"La fila mide {measured.RowHeight} y el paso más largo ocupa {measured.LongestBlock}.");

        // Un peldaño por fila y tres filas: el tambor mide lo que mide una fila por tres.
        Assert.Equal(3d * measured.RowHeight, measured.DrumHeight);
    }

    [Fact]
    public void The_phase_column_holds_the_five_phases_in_the_indicator()
    {
        (double Width, double Margin) column = PhaseColumn();

        Assert.True(
            column.Width >= 140d,
            $"La columna de fase quedó en {column.Width}, más angosta que antes: el texto se corta más.");

        double total = 5d * (column.Width + (2d * column.Margin));

        Assert.True(
            total <= IndicatorContentWidth,
            $"Las cinco columnas suman {total} y en la tarjeta entran {IndicatorContentWidth}.");
    }

    [Fact]
    public void The_phase_name_under_the_ring_wraps_and_is_never_trimmed()
    {
        string xaml = ReadIndicator();

        int start = xaml.IndexOf("Text=\"{Binding Label}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "No se encontró el nombre de la fase debajo de la ruleta.");

        int end = xaml.IndexOf("/>", start, StringComparison.Ordinal);
        Assert.True(end > start, "El nombre de la fase quedó sin cerrar.");

        string label = xaml[start..end];

        Assert.Contains("TextWrapping=\"Wrap\"", label, StringComparison.Ordinal);
        Assert.DoesNotContain("TextTrimming", label, StringComparison.Ordinal);
    }

    /// <summary>Los 25 nombres del catálogo, medidos en el ancho y la tipografía reales del tambor.</summary>
    private static (string Name, int Lines)[] MeasureCatalogue()
    {
        (StepRoulette Roulette, double Width) drum = DrumInItsColumn();
        TextBlock centre = drum.Roulette.CurrentLabel;
        double pixelsPerDip = VisualTreeHelper.GetDpi(centre).PixelsPerDip;

        return SubprocessCatalog.All
            .Select(step => (
                step.Name,
                TextMeasure.LinesAt(step.Name, centre.FontFamily, centre.FontSize, drum.Width, pixelsPerDip)))
            .ToArray();
    }

    /// <summary>Una ruleta puesta en su columna real, medida y arreglada: de ahí sale el ancho del texto.</summary>
    private static (StepRoulette Roulette, double Width) DrumInItsColumn()
    {
        (double width, _) = PhaseColumn();

        StepRoulette roulette = new();
        Grid column = new() { Width = width };

        column.Children.Add(roulette);
        column.Measure(new Size(width, double.PositiveInfinity));
        column.Arrange(new Rect(0d, 0d, width, roulette.Height));
        column.UpdateLayout();

        return (roulette, roulette.CurrentLabel.ActualWidth);
    }

    /// <summary>Una ruleta ya colocada, como la deja la pantalla antes del primer giro.</summary>
    private static StepRoulette Settled()
    {
        StepRoulette roulette = new();

        roulette.PreviousStepText = "Cuenta las filas de cada hoja";
        roulette.CurrentStepText = "Deja registrado el resultado de cada jubilado";
        roulette.NextStepText = "Lee los valores de la PLANILLA";

        return roulette;
    }

    /// <summary>El ancho y el margen lateral que el indicador le da a cada columna de fase.</summary>
    private static (double Width, double Margin) PhaseColumn()
    {
        string xaml = ReadIndicator();

        Match column = Regex.Match(
            xaml,
            "<StackPanel Width=\"(?<width>[0-9.]+)\"\\s+Margin=\"(?<margin>[^\"]+)\"");

        Assert.True(column.Success, "El ítem de fase no declara el ancho y el margen de su columna.");

        string[] margin = column.Groups["margin"].Value.Split(',');

        Assert.Equal(4, margin.Length);

        return (
            double.Parse(column.Groups["width"].Value, System.Globalization.CultureInfo.InvariantCulture),
            double.Parse(margin[0], System.Globalization.CultureInfo.InvariantCulture));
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
