using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Pdf;

/// <summary>
/// §3 «El documento de la fase 3»: rótulos, mes en mayúsculas, importes en formato colombiano sin
/// decimales, la celda combinada de la columna TOTAL y la fila de cierre con la suma de lo que muestra el
/// documento.
/// </summary>
public sealed class PdfReportLayoutTests
{
    [Fact]
    public void La_primera_fila_del_grupo_lleva_el_total_y_las_demas_quedan_vacias()
    {
        PdfLayout layout = PdfReportLayout.From(Document(
            Row("91000110359", 1827368m, 3654736m),
            Row("91000110359", 1827368m, null)));

        Assert.Equal("$ 3.654.736", layout.DetailRows[0].Total);
        Assert.Equal(string.Empty, layout.DetailRows[1].Total);
    }

    [Fact]
    public void Un_concepto_propio_lleva_su_total_en_una_celda_de_una_sola_fila()
    {
        PdfLayout layout = PdfReportLayout.From(Document(
            Row(string.Empty, 148703m, 148703m)));

        PdfLayoutRow row = Assert.Single(layout.DetailRows);
        Assert.Equal("$ 148.703", row.Total);
    }

    [Fact]
    public void Un_concepto_muestra_su_texto_en_la_columna_de_la_poliza()
    {
        PdfLayout layout = PdfReportLayout.From(Document(
            new PdfReportRow("BETANCUR", "PROTECCIÓN", "AHORRO PARA VACACIONES", string.Empty, 148703m, 148703m)));

        PdfLayoutRow row = Assert.Single(layout.DetailRows);
        Assert.Equal("AHORRO PARA VACACIONES", row.Poliza);
        Assert.Equal("AHORRO PARA VACACIONES", row.Concepto);
    }

    [Fact]
    public void La_fila_de_cierre_suma_lo_que_muestra_el_documento()
    {
        PdfLayout layout = PdfReportLayout.From(Document(
            Row("91000110359", 1827368m, 3654736m),
            Row("91000110359", 1827368m, null),
            Row(string.Empty, 148703m, 148703m)));

        Assert.Equal("TOTALES", layout.TotalsLabel);
        Assert.Equal("$ 3.803.439", layout.GrandTotalText);
    }

    [Fact]
    public void El_mes_del_lote_va_en_mayusculas()
    {
        Assert.Equal("NOVIEMBRE", PdfReportLayout.MonthLabel(11));
        Assert.Equal("AGOSTO", PdfReportLayout.MonthLabel(8));
    }

    [Fact]
    public void El_titulo_lleva_el_anio_del_periodo()
    {
        PdfLayout layout = PdfReportLayout.From(Document(Row("91000110359", 1000m, 1000m)));

        Assert.Equal("REPORTE FACTURACIÓN MENSUAL FONPREBEL AÑO 2026", layout.Title);
    }

    [Fact]
    public void Los_importes_van_en_formato_colombiano_sin_decimales()
    {
        Assert.Equal("$ 3.654.736", PdfReportLayout.Money(3654736m));
        Assert.Equal("$ 48.699", PdfReportLayout.Money(48699.4m));
        Assert.Equal("$ 0", PdfReportLayout.Money(0m));
    }

    [Fact]
    public void La_tabla_tiene_las_seis_columnas_del_documento()
    {
        PdfLayout layout = PdfReportLayout.From(Document(Row("91000110359", 1000m, 1000m)));

        Assert.Equal(
            ["RIESGO ASEGURADO", "COMPAÑÍA", "CONCEPTO", "# PÓLIZA", "CUOTA MENSUAL", "TOTAL"],
            layout.ColumnHeaders);
    }

    private static PdfReportDocument Document(params PdfReportRow[] rows) =>
        new(2026, 11, "8123456", "MARIA MARLENY BETANCUR", PdfReportGrouping.Build(rows));

    private static PdfReportRow Row(string poliza, decimal cuota, decimal? total) =>
        new("BETANCUR", "SURA", "PRIMA PÓLIZA SALUD", poliza, cuota, total);
}
