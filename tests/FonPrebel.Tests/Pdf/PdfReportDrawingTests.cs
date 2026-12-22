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
/// §3, medido sobre el archivo generado y no sobre el modelo: la celda combinada del TOTAL tiene que
/// abarcar las filas del grupo, la fila de cierre tiene que cubrir las seis columnas, el logo no puede
/// invadir el bloque de identificación, los dos huecos de espacio en blanco que pidió el analista
/// (T104/S157) tienen que estar y un nombre largo tiene que repartirse dentro de su celda.
/// </summary>
/// <remarks>
/// Estas pruebas existen porque las anteriores pasaban con el dibujo mal: la fila <c>TOTALES</c> escribía el
/// importe sobre la columna CUOTA MENSUAL y el logo se comía la celda del nombre. El modelo estaba bien; lo
/// que estaba mal era dónde se dibujaba.
/// </remarks>
public sealed class PdfReportDrawingTests
{
    private const double TableRight = 555;
    private const double TotalColumnLeft = 493.2;

    private const string LongName = "MARIA MARLENY BETANCUR GIRALDO";

    /// <summary>Aire mínimo entre el logo y la tabla, en puntos: lo pedido en T104/S157 (logo → ~34 pt).</summary>
    private const double MinimumLogoGap = 34;

    /// <summary>Aire mínimo entre la tablita del asociado y la tabla de detalle, en puntos (T104/S157: ~18 pt).</summary>
    private const double MinimumIdentificationGap = 18;

    [Fact]
    public void La_fila_de_cierre_cubre_hasta_la_columna_del_total()
    {
        List<Rectangle> rectangles = Rectangles(Row("91000110359", 1000m, 1000m));

        // La fila de cierre es la más baja de la tabla: su coordenada vertical es la menor de la página.
        double closingRow = rectangles
            .Where(rectangle => Near(rectangle.X, 40))
            .Min(rectangle => rectangle.Y);

        Assert.Contains(
            rectangles,
            rectangle => Near(rectangle.Y, closingRow) && Near(rectangle.X + rectangle.Width, TableRight));
    }

    [Fact]
    public void La_celda_del_total_abarca_las_filas_del_grupo()
    {
        List<Rectangle> rectangles = Rectangles(
            Row("91000110359", 10m, 20m),
            Row("91000110359", 10m, null));

        Assert.Contains(
            rectangles,
            rectangle => Near(rectangle.X, TotalColumnLeft) && rectangle.Height > 30);
    }

    [Fact]
    public void El_logo_queda_arriba_del_bloque_de_identificacion()
    {
        List<Rectangle> rectangles = Rectangles(Row("91000110359", 1000m, 1000m));
        double identificationTop = rectangles
            .Where(rectangle => Near(rectangle.Width, 171.67))
            .Max(rectangle => rectangle.Y + rectangle.Height);

        double logoBottom = LogoBottom();

        Assert.True(
            logoBottom >= identificationTop + 5,
            $"El logo termina en {logoBottom:0.##} y la identificación empieza en {identificationTop:0.##}: se tocan.");
    }

    [Fact]
    public void El_logo_deja_aire_vertical_antes_de_la_tabla()
    {
        List<Rectangle> rectangles = Rectangles(Row("91000110359", 1000m, 1000m));
        double identificationTop = rectangles
            .Where(rectangle => Near(rectangle.Width, 171.67))
            .Max(rectangle => rectangle.Y + rectangle.Height);

        double gap = LogoBottom() - identificationTop;

        Assert.True(
            gap >= MinimumLogoGap - 0.05,
            $"Entre el logo y la tabla hay {gap:0.##} puntos: el analista pidió al menos {MinimumLogoGap}.");
    }

    [Fact]
    public void La_tabla_de_detalle_deja_aire_debajo_de_la_tablita_del_asociado()
    {
        List<Rectangle> rectangles = Rectangles(Row("91000110359", 1000m, 1000m));

        double identificationBottom = rectangles
            .Where(rectangle => Near(rectangle.Width, 171.67))
            .Min(rectangle => rectangle.Y);

        double detailTop = rectangles
            .Where(rectangle => Near(rectangle.X, 40) && Near(rectangle.Width, 113.3))
            .Max(rectangle => rectangle.Y + rectangle.Height);

        double gap = identificationBottom - detailTop;

        Assert.True(
            gap >= MinimumIdentificationGap - 0.05,
            $"Entre la tablita del asociado y la tabla de detalle hay {gap:0.##} puntos: el analista pidió al menos {MinimumIdentificationGap}.");
    }

    [Fact]
    public void Todo_el_contenido_queda_dentro_del_area_util_de_la_pagina()
    {
        // El caso de una página: el detalle corto sigue cabiendo en una sola hoja.
        List<string> single = PageContents(Row("91000110359", 1000m, 1000m));

        Assert.Single(single);
        AssertInsideUsableArea(single);

        // El caso de varias páginas: el aumento de los huecos no empuja ninguna fila fuera del papel.
        List<PdfReportRow> rows = [.. Enumerable.Range(0, 40).Select(index =>
            Row("91000110359", 100000m, index == 0 ? 4000000m : null))];

        List<string> pages = PageContents([.. rows]);

        Assert.True(pages.Count > 1, $"El detalle de 40 filas quedó en {pages.Count} página(s).");
        AssertInsideUsableArea(pages);
    }

    private static void AssertInsideUsableArea(List<string> pages)
    {
        double bottom = PdfReportPageWriter.Margin;
        double top = PdfReportPageWriter.PageHeight - PdfReportPageWriter.Margin;

        foreach (string page in pages)
        {
            List<Rectangle> rectangles = ParseRectangles(page);

            Assert.NotEmpty(rectangles);
            Assert.All(rectangles, rectangle =>
            {
                Assert.True(
                    rectangle.Y >= bottom - 0.05,
                    $"Una celda empieza en {rectangle.Y:0.##}, por debajo del margen inferior ({bottom}).");
                Assert.True(
                    rectangle.Y + rectangle.Height <= top + 0.05,
                    $"Una celda termina en {rectangle.Y + rectangle.Height:0.##}, por encima del margen superior ({top}).");
            });

            Match logo = Regex.Match(page, @"q (-?[\d.]+) 0 0 (-?[\d.]+) (-?[\d.]+) (-?[\d.]+) cm");

            Assert.True(logo.Success, "El PDF no trae la imagen del logo.");

            double logoBottom = Number(logo.Groups[4].Value);
            double logoTop = logoBottom + Number(logo.Groups[2].Value);

            Assert.True(logoBottom >= bottom - 0.05, $"El logo empieza en {logoBottom:0.##}, fuera del área útil.");
            Assert.True(logoTop <= top + 0.05, $"El logo termina en {logoTop:0.##}, fuera del área útil.");
        }
    }

    [Fact]
    public void Un_nombre_largo_se_reparte_dentro_de_su_celda()
    {
        List<Rectangle> rectangles = Rectangles(
            Row("91000110359", 1000m, 1000m));

        Rectangle nameCell = rectangles
            .Where(rectangle => Near(rectangle.X, 383.33) && rectangle.Y < 740)
            .MaxBy(rectangle => rectangle.Height)!;

        Assert.True(
            nameCell.Height > 20,
            $"La celda del nombre mide {nameCell.Height:0.##} de alto: el nombre no se repartió en líneas.");
        Assert.True(Near(nameCell.X + nameCell.Width, TableRight), "La celda del nombre se sale del ancho útil.");
    }

    private static bool Near(double left, double right) => Math.Abs(left - right) < 0.5;

    private static PdfReportRow Row(string poliza, decimal cuota, decimal? total) =>
        new("BETANCUR", "SURA", "PRIMA", poliza, cuota, total);

    private static double LogoBottom()
    {
        Match match = Regex.Match(Content(), @"q (-?[\d.]+) 0 0 (-?[\d.]+) (-?[\d.]+) (-?[\d.]+) cm");

        Assert.True(match.Success, "El PDF no trae la imagen del logo.");

        return Number(match.Groups[4].Value);
    }

    private static List<Rectangle> Rectangles(params PdfReportRow[] rows) => ParseRectangles(Content(rows));

    private static List<Rectangle> ParseRectangles(string content) =>
    [
        .. Regex
            .Matches(content, @"(-?[\d.]+) (-?[\d.]+) (-?[\d.]+) (-?[\d.]+) re")
            .Select(match => new Rectangle(
                Number(match.Groups[1].Value),
                Number(match.Groups[2].Value),
                Number(match.Groups[3].Value),
                Number(match.Groups[4].Value))),
    ];

    /// <summary>El flujo de contenido de cada página del documento que arman las filas indicadas.</summary>
    private static List<string> PageContents(params PdfReportRow[] rows)
    {
        PdfReportRow[] detailRows = rows.Length == 0
            ? [Row("91000110359", 1000m, 1000m)]
            : rows;

        PdfReportDocument document = new(
            2026,
            11,
            "8123456",
            LongName,
            PdfReportGrouping.Build(detailRows));

        byte[] bytes = new PdfReportBuilder().Build(document);

        using PdfDocument pdf = PdfReader.Open(new MemoryStream(bytes), "8123456", PdfDocumentOpenMode.ReadOnly);

        return
        [
            .. Enumerable.Range(0, pdf.PageCount).Select(page => Encoding.Latin1.GetString(
                pdf.Pages[page].Contents.CreateSingleContent().Stream.UnfilteredValue)),
        ];
    }

    private static string Content(params PdfReportRow[] rows)
    {
        PdfReportRow[] detailRows = rows.Length == 0
            ? [Row("91000110359", 1000m, 1000m)]
            : rows;

        PdfReportDocument document = new(
            2026,
            11,
            "8123456",
            LongName,
            PdfReportGrouping.Build(detailRows));

        byte[] bytes = new PdfReportBuilder().Build(document);

        using PdfDocument pdf = PdfReader.Open(new MemoryStream(bytes), "8123456", PdfDocumentOpenMode.ReadOnly);

        return Encoding.Latin1.GetString(pdf.Pages[0].Contents.CreateSingleContent().Stream.UnfilteredValue);
    }

    private static double Number(string value) => double.Parse(value, CultureInfo.InvariantCulture);

    private sealed record Rectangle(double X, double Y, double Width, double Height);
}
