using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Pdf;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;

namespace FonPrebel.Tests.Pdf;

/// <summary>
/// §3 puntos 4 y 5, medidos sobre el archivo generado y no sobre el modelo: la celda combinada del TOTAL
/// tiene que ocupar la columna TOTAL y abarcar las filas del grupo, y la fila de cierre tiene que cubrir las
/// seis columnas.
/// </summary>
/// <remarks>
/// Estas pruebas existen porque las otras dieciséis pasaban con el dibujo mal: la fila <c>TOTALES</c>
/// escribía el importe sobre la columna CUOTA MENSUAL y dejaba la columna TOTAL vacía. El modelo estaba
/// bien; lo que estaba mal era dónde se dibujaba.
/// </remarks>
public sealed class PdfReportDrawingTests
{
    [Fact]
    public void La_fila_de_cierre_cubre_hasta_la_columna_del_total()
    {
        List<Rectangle> rectangles = Rectangles(Row("91000110359", 1000m, 1000m));

        // La fila de cierre es la más baja de la tabla: su coordenada vertical es la menor de la página.
        double filaDeCierre = rectangles
            .Where(rectangle => Near(rectangle.X, 40))
            .Min(rectangle => rectangle.Y);

        Assert.Contains(
            rectangles,
            rectangle => Near(rectangle.Y, filaDeCierre) && Near(rectangle.X + rectangle.Width, 555));
    }

    [Fact]
    public void La_celda_del_total_abarca_las_filas_del_grupo()
    {
        List<Rectangle> rectangles = Rectangles(
            Row("91000110359", 10m, 20m),
            Row("91000110359", 10m, null));

        Assert.Contains(rectangles, rectangle => Near(rectangle.X, 493.2) && rectangle.Height > 30);
    }

    private static bool Near(double left, double right) => Math.Abs(left - right) < 0.5;

    private static PdfReportRow Row(string poliza, decimal cuota, decimal? total) =>
        new("BETANCUR", "SURA", "PRIMA", poliza, cuota, total);

    private static List<Rectangle> Rectangles(params PdfReportRow[] rows)
    {
        PdfReportDocument document = new(
            2026,
            11,
            "8123456",
            "MARÍA PEÑA MUÑÓZ",
            PdfReportGrouping.Build(rows));

        byte[] bytes = new PdfReportBuilder().Build(document);

        using PdfDocument pdf = PdfReader.Open(new MemoryStream(bytes), "8123456", PdfDocumentOpenMode.ReadOnly);

        string content = Encoding.Latin1.GetString(
            pdf.Pages[0].Contents.CreateSingleContent().Stream.UnfilteredValue);

        return
        [
            .. Regex
                .Matches(content, @"(-?[\d.]+) (-?[\d.]+) (-?[\d.]+) (-?[\d.]+) re")
                .Select(match => new Rectangle(
                    Number(match.Groups[1].Value),
                    Number(match.Groups[2].Value),
                    Number(match.Groups[3].Value),
                    Number(match.Groups[4].Value))),
        ];
    }

    private static double Number(string value) => double.Parse(value, CultureInfo.InvariantCulture);

    private sealed record Rectangle(double X, double Y, double Width, double Height);
}
