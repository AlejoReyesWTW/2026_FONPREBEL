using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// A91: la única forma de saber si un texto entra en su renglón es medirlo con la tipografía real, no contar
/// letras. Este ayudante envuelve <see cref="FormattedText"/> —el mismo motor que usa WPF para dibujar el
/// texto— así que la cuenta de renglones de la prueba es la que va a hacer la pantalla.
/// </summary>
internal static class TextMeasure
{
    /// <summary>El alto de un renglón de esa tipografía, en píxeles.</summary>
    internal static double LineHeight(FontFamily family, double fontSize, double pixelsPerDip) =>
        Of("Ágil", family, fontSize, pixelsPerDip).Height;

    /// <summary>
    /// Cuántos renglones ocupa el texto al envolverlo en un ancho de <paramref name="width"/> píxeles. El
    /// número sale del alto medido: un renglón por cada alto de renglón que entra en el bloque.
    /// </summary>
    internal static int LinesAt(
        string text,
        FontFamily family,
        double fontSize,
        double width,
        double pixelsPerDip) =>
        (int)Math.Ceiling((HeightAt(text, family, fontSize, width, pixelsPerDip)
            / LineHeight(family, fontSize, pixelsPerDip)) - 0.05d);

    /// <summary>El alto real del texto ya envuelto en ese ancho, en píxeles.</summary>
    internal static double HeightAt(
        string text,
        FontFamily family,
        double fontSize,
        double width,
        double pixelsPerDip)
    {
        FormattedText wrapped = Of(text, family, fontSize, pixelsPerDip);
        wrapped.MaxTextWidth = width;

        return wrapped.Height;
    }

    /// <summary>Ancho de una sola línea sin envolver, en píxeles.</summary>
    internal static double SingleLineWidth(
        string text,
        FontFamily family,
        double fontSize,
        double pixelsPerDip) =>
        Of(text, family, fontSize, pixelsPerDip).WidthIncludingTrailingWhitespace;

    private static FormattedText Of(string text, FontFamily family, double fontSize, double pixelsPerDip) =>
        new(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            fontSize,
            Brushes.Black,
            pixelsPerDip);
}
