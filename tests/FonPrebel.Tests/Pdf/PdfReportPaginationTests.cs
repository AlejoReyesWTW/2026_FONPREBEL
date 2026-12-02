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
/// §3: el documento de un jubilado con muchas pólizas no puede perder filas. El salto de página se
/// decidía una sola vez por grupo, así que un grupo más alto que la página se dibujaba igual y el resto
/// quedaba fuera del papel, sin que ninguna prueba lo notara.
/// </summary>
/// <remarks>
/// También se afirma que el logo llega a la página: el requisito lo pide y hasta ahora ninguna prueba lo
/// miraba, de modo que si el recurso cambiaba de nombre el documento salía sin logo en silencio.
/// </remarks>
public sealed class PdfReportPaginationTests
{
    [Fact]
    public void Un_grupo_mas_alto_que_la_pagina_ocupa_varias_paginas()
    {
        using PdfDocument pdf = Open(Build(Rows(40)));

        Assert.True(pdf.PageCount > 1, $"El documento quedó en {pdf.PageCount} página con 40 filas de detalle.");
    }

    [Fact]
    public void Ninguna_fila_queda_fuera_del_papel()
    {
        using PdfDocument pdf = Open(Build(Rows(40)));

        List<double> rowTops = [];

        for (int page = 0; page < pdf.PageCount; page++)
        {
            string content = Encoding.Latin1.GetString(
                pdf.Pages[page].Contents.CreateSingleContent().Stream.UnfilteredValue);

            // Las celdas de la primera columna del detalle: x = 40 y alto de fila.
            rowTops.AddRange(Regex
                .Matches(content, @"40 (-?[\d.]+) 113\.3 [\d.]+ re")
                .Select(match => double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)));
        }

        Assert.True(rowTops.Count >= 40, $"Se contaron {rowTops.Count} filas del detalle.");
        Assert.All(rowTops, top => Assert.InRange(top, 40, 842 - 40));
    }

    [Fact]
    public void El_logo_se_dibuja_en_la_pagina()
    {
        using PdfDocument pdf = Open(Build(Rows(1)));

        string content = Encoding.Latin1.GetString(
            pdf.Pages[0].Contents.CreateSingleContent().Stream.UnfilteredValue);

        Assert.Matches(@"q -?[\d.]+ 0 0 -?[\d.]+ (-?[\d.]+) (-?[\d.]+) cm", content);
        Assert.Contains("Do", content, StringComparison.Ordinal);
    }

    private static PdfReportRow[] Rows(int count)
    {
        List<PdfReportRow> rows = [];
        decimal cuota = 100000m;

        for (int index = 0; index < count; index++)
        {
            rows.Add(new PdfReportRow(
                "BETANCUR GIRALDO MARIA MARLENY",
                "SURA",
                "PRIMA PÓLIZA SALUD SURA",
                "91000110359",
                cuota,
                index == 0 ? cuota : null));
        }

        return [.. rows];
    }

    private static byte[] Build(PdfReportRow[] rows) =>
        new PdfReportBuilder().Build(new PdfReportDocument(
            2026,
            11,
            "8123456",
            "MARIA MARLENY BETANCUR GIRALDO",
            PdfReportGrouping.Build(rows)));

    private static PdfDocument Open(byte[] bytes) =>
        PdfReader.Open(new MemoryStream(bytes), "8123456", PdfDocumentOpenMode.ReadOnly);
}
