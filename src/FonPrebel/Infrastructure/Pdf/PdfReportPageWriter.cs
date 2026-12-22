using FonPrebel.Application.Services;
using PdfSharpCore.Drawing;

namespace FonPrebel.Infrastructure.Pdf;

/// <summary>
/// Geometría y dibujo de las tres secciones del documento de la fase 3: el encabezado, el bloque de
/// identificación y la tabla de detalle con su fila de cierre (§3 de la especificación).
/// </summary>
/// <remarks>
/// Está separado del generador para que el generador se lea como lo que es —el recorrido de los grupos y el
/// salto de página— y no como una lista de coordenadas. Además mantiene cada archivo por debajo del tope de
/// 400 líneas que el proyecto se puso como regla.
/// </remarks>
internal static class PdfReportPageWriter
{
    /// <summary>Ancho de la página A4 vertical, en puntos.</summary>
    internal const double PageWidth = 595;

    /// <summary>Alto de la página A4 vertical, en puntos.</summary>
    internal const double PageHeight = 842;

    /// <summary>Margen en los cuatro lados, en puntos.</summary>
    internal const double Margin = 40;

    /// <summary>Aire entre el borde de la celda y su texto, en puntos.</summary>
    internal const double CellPadding = 3;

    /// <summary>Alto mínimo de una fila del detalle, en puntos.</summary>
    internal const double MinimumRowHeight = 16;

    /// <summary>Ancho del logo del encabezado, en puntos.</summary>
    internal const double LogoWidth = 72;

    /// <summary>Alto de la fila de encabezados de la tabla, en puntos.</summary>
    internal const double HeaderRowHeight = 16;

    /// <summary>Alto de cada una de las dos filas del bloque de identificación, en puntos.</summary>
    internal const double IdentificationRowHeight = 18;

    /// <summary>
    /// Aire en blanco entre el logo del encabezado y el bloque de identificación, en puntos. T104/S157: el
    /// analista pidió más aire del que dejaban los 24 puntos de S113/T61; queda en unos doce milímetros.
    /// </summary>
    internal const double LogoToTableGap = 34;

    /// <summary>
    /// Aire en blanco entre el bloque de identificación del asociado y la tabla de detalle, en puntos.
    /// T104/S157: el analista pidió más aire del que dejaban los 12 puntos anteriores; queda en unos seis
    /// milímetros y medio.
    /// </summary>
    internal const double IdentificationToTableGap = 18;

    /// <summary>Interlineado relativo al tamaño de la fuente.</summary>
    private const double LineSpacing = 1.35;

    /// <summary>Reparto del ancho útil entre las seis columnas del detalle.</summary>
    private static readonly double[] ColumnFractions = [0.22, 0.14, 0.24, 0.16, 0.12, 0.12];

    /// <summary>Ancho útil: la página menos los dos márgenes.</summary>
    internal static double ContentWidth => PageWidth - (2 * Margin);

    /// <summary>Coordenada vertical a partir de la cual hay que pasar a otra página.</summary>
    internal static double Bottom => PageHeight - Margin;

    /// <summary>Ancho de cada una de las seis columnas del detalle.</summary>
    internal static double[] ColumnWidths() => [.. ColumnFractions.Select(fraction => fraction * ContentWidth)];

    /// <summary>Alto de una línea de texto de la fuente indicada.</summary>
    internal static double LineHeight(XFont font) => font.Size * LineSpacing;

    /// <summary>Dibuja el logo arriba a la derecha y el título centrado; devuelve dónde sigue el contenido.</summary>
    internal static double DrawTitle(XGraphics graphics, PdfLayout layout, XImage? logo, XFont titleFont)
    {
        double y = Margin;
        double logoBottom = y;

        if (logo is not null)
        {
            double logoHeight = logo.PixelHeight * (LogoWidth / logo.PixelWidth);
            graphics.DrawImage(logo, new XRect(PageWidth - Margin - LogoWidth, y, LogoWidth, logoHeight));
            logoBottom = y + logoHeight;
        }

        double titleTop = y + 6;

        graphics.DrawString(
            layout.Title,
            titleFont,
            XBrushes.Black,
            new XRect(Margin, titleTop, ContentWidth, 20),
            XStringFormats.TopCenter);

        // El bloque de identificación empieza debajo del logo: si arrancara antes, el logo le comería la
        // celda del nombre, que es la más larga de las tres. S113/T61 dejó un margen vertical claro antes de
        // la tabla y T104/S157 lo pidió más grande: el hueco vive en <see cref="LogoToTableGap"/>.
        return Math.Max(titleTop + 28, logoBottom + LogoToTableGap);
    }

    /// <summary>Dibuja el bloque MES / CÉDULA ASOCIADO / NOMBRE ASOCIADO, con rótulos y valores.</summary>
    /// <remarks>
    /// La fila de valores reparte el texto en las líneas que hagan falta: un nombre completo no entra en un
    /// tercio del ancho, y cortarlo o dejarlo salirse de la celda es perder el dato del asociado.
    /// </remarks>
    internal static double DrawIdentification(
        XGraphics graphics,
        PdfLayout layout,
        XFont headerFont,
        XFont valueFont,
        XPen border,
        double y)
    {
        double columnWidth = ContentWidth / 3;
        string[] headers = [PdfReportLayout.MonthHeader, PdfReportLayout.CedulaHeader, PdfReportLayout.NameHeader];
        string[] values = [layout.MonthLabel, layout.CedulaLabel, layout.NameLabel];

        List<List<string>> wrapped = [.. values.Select(value =>
            Wrap(graphics, value, valueFont, columnWidth - (2 * CellPadding)))];

        double valueHeight = Math.Max(
            IdentificationRowHeight,
            (wrapped.Max(lines => lines.Count) * LineHeight(valueFont)) + (2 * CellPadding));

        for (int column = 0; column < 3; column++)
        {
            double x = Margin + (column * columnWidth);

            graphics.DrawRectangle(border, x, y, columnWidth, IdentificationRowHeight);
            graphics.DrawRectangle(border, x, y + IdentificationRowHeight, columnWidth, valueHeight);

            graphics.DrawString(
                headers[column],
                headerFont,
                XBrushes.Black,
                new XRect(x + CellPadding, y, columnWidth - (2 * CellPadding), IdentificationRowHeight),
                XStringFormats.CenterLeft);

            double lineHeight = LineHeight(valueFont);
            double textTop = y + IdentificationRowHeight + ((valueHeight - (wrapped[column].Count * lineHeight)) / 2);

            for (int index = 0; index < wrapped[column].Count; index++)
            {
                graphics.DrawString(
                    wrapped[column][index],
                    valueFont,
                    XBrushes.Black,
                    new XRect(x + CellPadding, textTop + (index * lineHeight), columnWidth - (2 * CellPadding), lineHeight),
                    XStringFormats.CenterLeft);
            }
        }

        return y + IdentificationRowHeight + valueHeight + IdentificationToTableGap;
    }

    /// <summary>Dibuja la fila de encabezados de la tabla de detalle.</summary>
    internal static double DrawTableHeader(
        XGraphics graphics,
        PdfLayout layout,
        XFont font,
        XBrush fill,
        XPen border,
        double[] columnWidths,
        double y)
    {
        List<List<string>> wrapped = [.. layout.ColumnHeaders.Select((header, column) =>
            Wrap(graphics, header, font, columnWidths[column] - (2 * CellPadding)))];

        double height = Math.Max(
            HeaderRowHeight,
            (wrapped.Max(lines => lines.Count) * LineHeight(font)) + (2 * CellPadding));

        double x = Margin;

        for (int column = 0; column < layout.ColumnHeaders.Count; column++)
        {
            graphics.DrawRectangle(fill, x, y, columnWidths[column], height);
            DrawCell(graphics, wrapped[column], font, border, columnWidths[column], x, y, height);

            x += columnWidths[column];
        }

        return y + height;
    }

    /// <summary>Dibuja una celda con su texto ya repartido en líneas.</summary>
    internal static void DrawCell(
        XGraphics graphics,
        IReadOnlyList<string> lines,
        XFont font,
        XPen border,
        double width,
        double x,
        double y,
        double height)
    {
        graphics.DrawRectangle(border, x, y, width, height);

        double lineHeight = LineHeight(font);
        double textTop = y + ((height - (lines.Count * lineHeight)) / 2);

        for (int index = 0; index < lines.Count; index++)
        {
            graphics.DrawString(
                lines[index],
                font,
                XBrushes.Black,
                new XRect(x + CellPadding, textTop + (index * lineHeight), width - (2 * CellPadding), lineHeight),
                XStringFormats.CenterLeft);
        }
    }

    /// <summary>Dibuja una celda que puede abarcar varias filas, como la columna TOTAL de un grupo.</summary>
    internal static void DrawSpanningCell(
        XGraphics graphics,
        XFont font,
        XPen border,
        double width,
        double x,
        double top,
        double height,
        string text)
    {
        graphics.DrawRectangle(border, x, top, width, height);
        graphics.DrawString(
            text,
            font,
            XBrushes.Black,
            new XRect(x + CellPadding, top, width - (2 * CellPadding), height),
            XStringFormats.Center);
    }

    /// <summary>Dibuja la fila de cierre: el rótulo alineado a la derecha y el total del documento.</summary>
    internal static void DrawTotalsRow(
        XGraphics graphics,
        PdfLayout layout,
        XFont font,
        XBrush fill,
        XPen border,
        double[] columnWidths,
        double y,
        double height)
    {
        double labelWidth = columnWidths.Take(5).Sum();
        double totalWidth = columnWidths[5];

        graphics.DrawRectangle(fill, Margin, y, labelWidth, height);
        graphics.DrawRectangle(border, Margin, y, labelWidth, height);

        graphics.DrawString(
            layout.TotalsLabel,
            font,
            XBrushes.Black,
            new XRect(Margin + CellPadding, y, labelWidth - (2 * CellPadding), height),
            XStringFormats.CenterRight);

        DrawSpanningCell(
            graphics,
            font,
            border,
            totalWidth,
            x: Margin + labelWidth,
            top: y,
            height: height,
            text: layout.GrandTotalText);
    }

    /// <summary>Reparte un texto en las líneas que caben en el ancho indicado; nunca devuelve una lista vacía.</summary>
    internal static List<string> Wrap(XGraphics graphics, string text, XFont font, double maximumWidth)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [string.Empty];
        }

        List<string> lines = [];
        string current = string.Empty;

        foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = current.Length == 0 ? word : $"{current} {word}";

            if (current.Length == 0 || graphics.MeasureString(candidate, font).Width <= maximumWidth)
            {
                current = candidate;

                continue;
            }

            lines.Add(current);
            current = word;
        }

        lines.Add(current);

        return lines;
    }
}
