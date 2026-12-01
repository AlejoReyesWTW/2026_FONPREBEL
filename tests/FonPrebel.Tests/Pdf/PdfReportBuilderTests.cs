using System.IO;
using System.Text;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Pdf;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;

namespace FonPrebel.Tests.Pdf;

/// <summary>
/// §2.11 y §3: cada PDF se protege apenas termina de generarse y la contraseña de apertura es la cédula del
/// jubilado sin puntos. La prueba abre el archivo de verdad: no alcanza con que la configuración diga que
/// está cifrado.
/// </summary>
public sealed class PdfReportBuilderTests
{
    private const string Cedula = "8123456";

    [Fact]
    public void Genera_un_archivo_pdf()
    {
        byte[] bytes = Build();

        Assert.True(bytes.Length > 1000, $"El archivo tiene {bytes.Length} bytes.");
        Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
    }

    [Fact]
    public void Se_abre_con_la_cedula_del_jubilado()
    {
        using PdfDocument pdf = PdfReader.Open(new MemoryStream(Build()), Cedula, PdfDocumentOpenMode.ReadOnly);

        Assert.Equal(1, pdf.PageCount);
    }

    [Fact]
    public void No_se_abre_con_otra_contrasena()
    {
        byte[] bytes = Build();

        Exception? failure = Record.Exception(() => PdfReader.Open(new MemoryStream(bytes), "7654321", PdfDocumentOpenMode.ReadOnly));

        Assert.NotNull(failure);
    }

    [Fact]
    public void Genera_un_documento_por_grupo_sin_depender_del_tamano_del_detalle()
    {
        byte[] bytes = Build(
        [
            Row("91000110359", 1827368m, 3654736m),
            Row("91000110359", 1827368m, null),
            Row("81000602371", 500000m, 500000m),
            Row(string.Empty, 148703m, 148703m),
        ]);

        using PdfDocument pdf = PdfReader.Open(new MemoryStream(bytes), Cedula, PdfDocumentOpenMode.ReadOnly);

        Assert.Equal(1, pdf.PageCount);
    }

    private static byte[] Build(params PdfReportRow[] rows)
    {
        PdfReportRow[] detailRows = rows.Length == 0
            ? [Row("91000110359", 1827368m, 3654736m)]
            : rows;

        PdfReportDocument document = new(
            2026,
            11,
            Cedula,
            "MARIA MARLENY BETANCUR",
            PdfReportGrouping.Build(detailRows));

        return new PdfReportBuilder().Build(document);
    }

    private static PdfReportRow Row(string poliza, decimal cuota, decimal? total) =>
        new("BETANCUR", "SURA", "PRIMA PÓLIZA SALUD", poliza, cuota, total);
}
