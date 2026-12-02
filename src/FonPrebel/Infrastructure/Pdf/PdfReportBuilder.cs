using System.IO;
using System.Reflection;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using PdfSharpCore.Drawing;
using PdfSharpCore.Fonts;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.Security;

namespace FonPrebel.Infrastructure.Pdf;

/// <summary>
/// Genera el PDF de un jubilado con la librería PdfSharpCore (licencia MIT, §3 de la especificación) y lo
/// entrega ya cifrado con su cédula.
/// </summary>
/// <remarks>
/// <para>
/// La geometría vive en <see cref="PdfReportPageWriter"/>; acá queda el recorrido: encabezado, bloque de
/// identificación, grupos del detalle —uno por celda combinada de TOTAL—, salto de página cuando no cabe y
/// fila de cierre.
/// </para>
/// <para>
/// El cifrado es <see cref="PdfDocumentSecurityLevel.Encrypted128Bit"/>. PdfSharpCore no expone AES de 256
/// bits —esa variante llegó con PDF 2.0 y esta bifurcación conserva la API de la versión 1.5—, así que el
/// archivo queda con el manejador estándar de 128 bits, que abren todos los lectores.
/// </para>
/// <para>
/// La contraseña de apertura es la cédula sin puntos (§2.11). La de propietario es la misma: no se inventa
/// un secreto que después nadie pueda administrar, y los permisos de impresión y accesibilidad quedan
/// abiertos porque el jubilado tiene que poder leer e imprimir su cuenta de cobro.
/// </para>
/// </remarks>
public sealed class PdfReportBuilder : IPdfReportBuilder
{
    private static readonly object FontResolverLock = new();
    private static bool _fontResolverReady;

    /// <inheritdoc />
    public byte[] Build(PdfReportDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        EnsureFontResolver();

        PdfLayout layout = PdfReportLayout.From(document);
        PdfFonts fonts = new(
            Title: new XFont("Arial", 12, XFontStyle.Bold),
            IdentificationHeader: new XFont("Arial", 7, XFontStyle.Bold),
            IdentificationValue: new XFont("Arial", 9, XFontStyle.Regular),
            TableHeader: new XFont("Arial", 7, XFontStyle.Bold),
            Cell: new XFont("Arial", 7.5, XFontStyle.Regular),
            Total: new XFont("Arial", 7.5, XFontStyle.Bold));

        PdfStyle style = new(
            Border: new XPen(XColors.Black, 0.5),
            HeaderFill: new XSolidBrush(XColor.FromArgb(235, 235, 235)),
            ColumnWidths: PdfReportPageWriter.ColumnWidths());

        using XImage? logo = LoadLogo();
        using PdfDocument pdf = new();

        XGraphics graphics = XGraphics.FromPdfPage(NewPage(pdf));

        try
        {
            double y = PdfReportPageWriter.DrawTitle(graphics, layout, logo, fonts.Title);
            y = PdfReportPageWriter.DrawIdentification(
                graphics,
                layout,
                fonts.IdentificationHeader,
                fonts.IdentificationValue,
                style.Border,
                y);
            y = PdfReportPageWriter.DrawTableHeader(graphics, layout, fonts.TableHeader, style.HeaderFill, style.Border, style.ColumnWidths, y);

            y = DrawGroups(pdf, layout, document, logo, fonts, style, ref graphics, y);

            y = EnsureSpaceForTotals(pdf, layout, logo, fonts, style, ref graphics, y);

            PdfReportPageWriter.DrawTotalsRow(
                graphics,
                layout,
                fonts.Total,
                style.HeaderFill,
                style.Border,
                style.ColumnWidths,
                y,
                Math.Max(
                    PdfReportPageWriter.MinimumRowHeight,
                    PdfReportPageWriter.LineHeight(fonts.Total) + (2 * PdfReportPageWriter.CellPadding)));
        }
        finally
        {
            graphics.Dispose();
        }

        Protect(pdf, document.Cedula);

        using MemoryStream output = new();
        pdf.Save(output, false);

        return output.ToArray();
    }

    /// <summary>Dibuja los grupos del detalle y devuelve dónde quedó el cursor vertical.</summary>
    private static double DrawGroups(
        PdfDocument pdf,
        PdfLayout layout,
        PdfReportDocument document,
        XImage? logo,
        PdfFonts fonts,
        PdfStyle style,
        ref XGraphics graphics,
        double y)
    {
        int layoutIndex = 0;

        foreach (PdfReportGroup group in document.Groups)
        {
            List<List<List<string>>> cells = [];
            List<double> heights = [];

            for (int index = 0; index < group.Rows.Count; index++)
            {
                PdfLayoutRow row = layout.DetailRows[layoutIndex + index];

                cells.Add(
                [
                    PdfReportPageWriter.Wrap(graphics, row.RiesgoAsegurado, fonts.Cell, Inner(style, 0)),
                    PdfReportPageWriter.Wrap(graphics, row.Compania, fonts.Cell, Inner(style, 1)),
                    PdfReportPageWriter.Wrap(graphics, row.Concepto, fonts.Cell, Inner(style, 2)),
                    PdfReportPageWriter.Wrap(graphics, row.Poliza, fonts.Cell, Inner(style, 3)),
                    PdfReportPageWriter.Wrap(graphics, row.CuotaMensual, fonts.Cell, Inner(style, 4)),
                ]);

                heights.Add(Math.Max(
                    PdfReportPageWriter.MinimumRowHeight,
                    (cells[^1].Max(lines => lines.Count) * PdfReportPageWriter.LineHeight(fonts.Cell)) +
                    (2 * PdfReportPageWriter.CellPadding)));
            }

            int groupStart = layoutIndex;
            layoutIndex += group.Rows.Count;

            double groupHeight = heights.Sum();

            // El salto de página se decide fila por fila: un grupo más alto que la página se reparte en
            // varias y la celda combinada del TOTAL se dibuja en cada tramo. Antes se decidía una sola vez
            // por grupo, así que un grupo largo se dibujaba igual y las últimas filas quedaban fuera del
            // papel, sin que nada lo notara.
            double segmentTop = y;
            string totalText = layout.DetailRows[groupStart].Total;

            for (int row = 0; row < cells.Count; row++)
            {
                if (y + heights[row] > PdfReportPageWriter.Bottom && y > segmentTop)
                {
                    DrawGroupTotalSpan(graphics, fonts, style, segmentTop, y - segmentTop, totalText);

                    graphics.Dispose();
                    graphics = XGraphics.FromPdfPage(NewPage(pdf));
                    y = PdfReportPageWriter.DrawTitle(graphics, layout, logo, fonts.Title);
                    y = PdfReportPageWriter.DrawTableHeader(graphics, layout, fonts.TableHeader, style.HeaderFill, style.Border, style.ColumnWidths, y);
                    segmentTop = y;
                }

                double x = PdfReportPageWriter.Margin;

                for (int column = 0; column < 5; column++)
                {
                    PdfReportPageWriter.DrawCell(graphics, cells[row][column], fonts.Cell, style.Border, style.ColumnWidths[column], x, y, heights[row]);

                    x += style.ColumnWidths[column];
                }

                y += heights[row];
            }

            DrawGroupTotalSpan(graphics, fonts, style, segmentTop, y - segmentTop, totalText);

            _ = groupHeight;
        }

        return y;
    }

    /// <summary>Dibuja la celda combinada del TOTAL del tramo de grupo que se está dibujando.</summary>
    private static void DrawGroupTotalSpan(
        XGraphics graphics,
        PdfFonts fonts,
        PdfStyle style,
        double top,
        double height,
        string text)
    {
        if (height <= 0)
        {
            return;
        }

        PdfReportPageWriter.DrawSpanningCell(
            graphics,
            fonts.Total,
            style.Border,
            style.ColumnWidths[5],
            x: PdfReportPageWriter.Margin + style.ColumnWidths.Take(5).Sum(),
            top: top,
            height: height,
            text: text);
    }

    /// <summary>Si la fila de cierre no cabe, abre otra página con el encabezado repetido.</summary>
    private static double EnsureSpaceForTotals(
        PdfDocument pdf,
        PdfLayout layout,
        XImage? logo,
        PdfFonts fonts,
        PdfStyle style,
        ref XGraphics graphics,
        double y)
    {
        double height = Math.Max(
            PdfReportPageWriter.MinimumRowHeight,
            PdfReportPageWriter.LineHeight(fonts.Total) + (2 * PdfReportPageWriter.CellPadding));

        if (y + height <= PdfReportPageWriter.Bottom)
        {
            return y;
        }

        graphics.Dispose();
        graphics = XGraphics.FromPdfPage(NewPage(pdf));

        double top = PdfReportPageWriter.DrawTitle(graphics, layout, logo, fonts.Title);

        return PdfReportPageWriter.DrawTableHeader(graphics, layout, fonts.TableHeader, style.HeaderFill, style.Border, style.ColumnWidths, top);
    }

    /// <summary>Ancho útil de la columna indicada, descontado el aire de los dos bordes.</summary>
    private static double Inner(PdfStyle style, int column) =>
        style.ColumnWidths[column] - (2 * PdfReportPageWriter.CellPadding);

    private static PdfPage NewPage(PdfDocument pdf)
    {
        PdfPage page = pdf.AddPage();
        page.Width = XUnit.FromPoint(PdfReportPageWriter.PageWidth);
        page.Height = XUnit.FromPoint(PdfReportPageWriter.PageHeight);

        return page;
    }

    private static void Protect(PdfDocument pdf, string cedula)
    {
        pdf.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.Encrypted128Bit;
        pdf.SecuritySettings.UserPassword = cedula;
        pdf.SecuritySettings.OwnerPassword = cedula;
        pdf.SecuritySettings.PermitPrint = true;
        pdf.SecuritySettings.PermitModifyDocument = false;
        pdf.SecuritySettings.PermitExtractContent = true;
        pdf.SecuritySettings.PermitAnnotations = false;
        pdf.SecuritySettings.PermitFormsFill = false;
        pdf.SecuritySettings.PermitAccessibilityExtractContent = true;
    }

    private static XImage? LoadLogo()
    {
        Assembly assembly = typeof(PdfReportBuilder).Assembly;
        string? name = assembly
            .GetManifestResourceNames()
            .FirstOrDefault(resource => resource.EndsWith("LogoFonprebelSinFondo.png", StringComparison.OrdinalIgnoreCase));

        if (name is null)
        {
            throw new InvalidOperationException(
                "El logo de Fonprebel no está incrustado en el ensamblado: sin él el documento de la fase 3 " +
                "no puede generarse (§3). Revisá el recurso `Assets\\LogoFonprebelSinFondo.png` del proyecto.");
        }

        byte[] bytes;

        using (Stream stream = assembly.GetManifestResourceStream(name)!)
        using (MemoryStream buffer = new())
        {
            stream.CopyTo(buffer);
            bytes = buffer.ToArray();
        }

        return XImage.FromStream(() => new MemoryStream(bytes));
    }

    private static void EnsureFontResolver()
    {
        if (_fontResolverReady)
        {
            return;
        }

        lock (FontResolverLock)
        {
            if (_fontResolverReady)
            {
                return;
            }

            try
            {
                GlobalFontSettings.FontResolver = new PdfSharpCore.Utils.FontResolver();
            }
            catch (InvalidOperationException)
            {
                // Ya hay un resolutor configurado: el primero gana y no es un error.
            }

            _fontResolverReady = true;
        }
    }

    /// <summary>Las seis fuentes del documento, para no pasarlas una por una.</summary>
    private sealed record PdfFonts(
        XFont Title,
        XFont IdentificationHeader,
        XFont IdentificationValue,
        XFont TableHeader,
        XFont Cell,
        XFont Total);

    /// <summary>Trazo, relleno de encabezados y anchos de columna.</summary>
    private sealed record PdfStyle(XPen Border, XBrush HeaderFill, double[] ColumnWidths);
}
