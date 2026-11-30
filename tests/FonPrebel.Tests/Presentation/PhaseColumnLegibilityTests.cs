using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// §2.25.2: las cinco fases entran en una sola fila del indicador y el nombre de la fase envuelve sin recortarse.
/// Estas dos comprobaciones vivían en la prueba de la ruleta porque el ancho de la columna se decidió midiendo
/// aquel texto; la ruleta se retiró (A93) y las dos siguen siendo ciertas para el indicador.
/// </summary>
public sealed class PhaseColumnLegibilityTests
{
    private const string IndicatorPath = "src/FonPrebel/Presentation/Views/Shared/PhaseStepIndicator.xaml";

    /// <summary>
    /// El ancho de contenido que la tarjeta de fases deja en la ventana de 1180: cinco columnas de fase tienen
    /// que entrar acá, o la quinta se va a la segunda fila y la pantalla pega un salto.
    /// </summary>
    private const double IndicatorContentWidth = 762d;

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
        Assert.True(start >= 0, "No se encontró el nombre de la fase debajo del anillo.");

        int end = xaml.IndexOf("/>", start, StringComparison.Ordinal);
        Assert.True(end > start, "El nombre de la fase quedó sin cerrar.");

        string label = xaml[start..end];

        Assert.Contains("TextWrapping=\"Wrap\"", label, StringComparison.Ordinal);
        Assert.DoesNotContain("TextTrimming", label, StringComparison.Ordinal);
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
            double.Parse(column.Groups["width"].Value, CultureInfo.InvariantCulture),
            double.Parse(margin[0], CultureInfo.InvariantCulture));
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
