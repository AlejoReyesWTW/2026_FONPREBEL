using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Pdf;

/// <summary>
/// S12 y §3 punto 4: las filas del detalle se agrupan con la misma regla de la planilla —las de la misma
/// póliza, seguidas, forman un grupo con su total; una póliza distinta o un concepto propio queda aparte— y
/// el total del grupo es el que la corrida escribió, nunca una suma hecha acá.
/// </summary>
public sealed class PdfReportGroupingTests
{
    [Fact]
    public void Agrupa_las_filas_seguidas_de_la_misma_poliza_en_un_solo_grupo()
    {
        IReadOnlyList<PdfReportGroup> groups = PdfReportGrouping.Build(
        [
            Row("91000110359", 1827368m, 3654736m),
            Row("91000110359", 1827368m, null),
        ]);

        PdfReportGroup group = Assert.Single(groups);
        Assert.Equal("91000110359", group.Clave);
        Assert.Equal(2, group.Rows.Count);
        Assert.Equal(3654736m, group.Total);
    }

    [Fact]
    public void Un_concepto_sin_poliza_queda_en_su_propio_grupo()
    {
        IReadOnlyList<PdfReportGroup> groups = PdfReportGrouping.Build(
        [
            Row("91000110359", 1827368m, 3654736m),
            Row("91000110359", 1827368m, null),
            Concepto("AHORRO PARA VACACIONES", 148703m, 148703m),
        ]);

        Assert.Equal(2, groups.Count);
        Assert.Equal(2, groups[0].Rows.Count);
        Assert.Equal("AHORRO PARA VACACIONES", groups[1].Clave);
        Assert.Equal(148703m, groups[1].Total);
    }

    [Fact]
    public void Dos_filas_del_mismo_concepto_seguidas_se_agrupan_igual_que_una_poliza()
    {
        IReadOnlyList<PdfReportGroup> groups = PdfReportGrouping.Build(
        [
            Concepto("FONDO NAVIDEÑO", 50000m, 100000m),
            Concepto("FONDO NAVIDEÑO", 50000m, null),
        ]);

        PdfReportGroup group = Assert.Single(groups);
        Assert.Equal("FONDO NAVIDEÑO", group.Clave);
        Assert.Equal(2, group.Rows.Count);
        Assert.Equal(100000m, group.Total);
    }

    [Fact]
    public void Dos_conceptos_distintos_seguidos_son_dos_grupos()
    {
        IReadOnlyList<PdfReportGroup> groups = PdfReportGrouping.Build(
        [
            Concepto("FONDO NAVIDEÑO", 50000m, 50000m),
            Concepto("AHORRO PARA VACACIONES", 70000m, 70000m),
        ]);

        Assert.Equal(2, groups.Count);
        Assert.Equal("FONDO NAVIDEÑO", groups[0].Clave);
        Assert.Equal("AHORRO PARA VACACIONES", groups[1].Clave);
    }

    [Fact]
    public void La_misma_poliza_en_dos_tramos_separados_son_dos_grupos()
    {
        IReadOnlyList<PdfReportGroup> groups = PdfReportGrouping.Build(
        [
            Row("91000110359", 1827368m, 1827368m),
            Row(string.Empty, 148703m, 148703m),
            Row("91000110359", 1827368m, 1827368m),
        ]);

        Assert.Equal(3, groups.Count);
        Assert.Equal("91000110359", groups[0].Clave);
        Assert.Equal("91000110359", groups[2].Clave);
    }

    [Fact]
    public void El_total_del_grupo_es_el_de_la_planilla_y_no_una_suma()
    {
        IReadOnlyList<PdfReportGroup> groups = PdfReportGrouping.Build(
        [
            Row("91000110359", 1000m, 999999m),
            Row("91000110359", 1000m, null),
            Row("91000110359", 1000m, null),
        ]);

        Assert.Equal(999999m, Assert.Single(groups).Total);
    }

    [Fact]
    public void Un_grupo_sin_total_no_produce_documento()
    {
        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() =>
            PdfReportGrouping.Build([Row("91000110359", 1000m, null)]));

        Assert.Contains("fila 1", failure.Message, StringComparison.Ordinal);
        Assert.Contains("91000110359", failure.Message, StringComparison.Ordinal);
    }

    private static PdfReportRow Row(string poliza, decimal cuota, decimal? total) =>
        new("BETANCUR", "SURA", "PRIMA PÓLIZA SALUD", poliza, cuota, total);

    private static PdfReportRow Concepto(string concepto, decimal cuota, decimal? total) =>
        new("BETANCUR", "PROTECCIÓN", concepto, string.Empty, cuota, total);
}
