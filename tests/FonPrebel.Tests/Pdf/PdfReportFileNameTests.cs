using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Pdf;

/// <summary>
/// S111/T59 (spec 0.41, §3 Fase 3): el PDF se llama con el nombre completo del jubilado, saneado para Windows,
/// recortado a 100 caracteres con la extensión, con la cédula como respaldo y el contador <c> (2)</c>, <c> (3)</c>…
/// cuando el nombre ya existe en la carpeta de destino.
/// </summary>
public sealed class PdfReportFileNameTests
{
    private const string Cedula = "8123456";

    [Fact]
    public void The_file_name_comes_from_the_retirees_full_name()
    {
        Assert.Equal("JUBILADO COMPLETO.pdf", PdfFileName.FileName("JUBILADO COMPLETO", Cedula));
    }

    [Fact]
    public void Invalid_windows_characters_are_replaced_with_an_underscore()
    {
        Assert.Equal(
            "ANA_LUZ_MARÍA.pdf",
            PdfFileName.FileName("ANA/LUZ:MARÍA", Cedula));
        Assert.Equal(
            "A_B_C_D_E_F_G_H_I_J.pdf",
            PdfFileName.FileName("A\\B/C:D*E?F\"G<H>I|J", Cedula));
    }

    [Fact]
    public void Control_characters_are_replaced_and_trailing_spaces_and_dots_are_removed()
    {
        Assert.Equal("JUAN_PÉREZ.pdf", PdfFileName.FileName("JUAN\u0007PÉREZ", Cedula));
        Assert.Equal("JUAN PÉREZ.pdf", PdfFileName.FileName("  JUAN   PÉREZ  ", Cedula));
        Assert.Equal("JUAN PÉREZ.pdf", PdfFileName.FileName("JUAN PÉREZ.. ", Cedula));
    }

    [Fact]
    public void A_long_name_is_cut_to_one_hundred_characters_counting_the_extension()
    {
        string name = PdfFileName.FileName(new string('A', 150), Cedula);

        Assert.Equal(PdfFileName.MaxLength, name.Length);
        Assert.EndsWith(PdfFileName.Extension, name, StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_name_falls_back_to_the_cedula()
    {
        Assert.Equal(Cedula + ".pdf", PdfFileName.FileName(null, Cedula));
        Assert.Equal(Cedula + ".pdf", PdfFileName.FileName("   ", Cedula));
        Assert.Equal(Cedula + ".pdf", PdfFileName.FileName("...", Cedula));
    }

    [Fact]
    public void Two_people_with_the_same_name_get_an_enumerated_file_without_overwriting()
    {
        using TempDirectory temp = new();

        string first = PdfFileName.UniquePath(temp.Path, "JUBILADO COMPLETO", Cedula);
        File.WriteAllBytes(first, [0x25, 0x50, 0x44, 0x46, 0x01]);

        string second = PdfFileName.UniquePath(temp.Path, "JUBILADO COMPLETO", Cedula);
        File.WriteAllBytes(second, [0x25, 0x50, 0x44, 0x46, 0x02]);

        string third = PdfFileName.UniquePath(temp.Path, "JUBILADO COMPLETO", Cedula);

        Assert.Equal(Path.Combine(temp.Path, "JUBILADO COMPLETO.pdf"), first);
        Assert.Equal(Path.Combine(temp.Path, "JUBILADO COMPLETO (2).pdf"), second);
        Assert.Equal(Path.Combine(temp.Path, "JUBILADO COMPLETO (3).pdf"), third);
        Assert.Equal([0x25, 0x50, 0x44, 0x46, 0x01], File.ReadAllBytes(first));
        Assert.Equal([0x25, 0x50, 0x44, 0x46, 0x02], File.ReadAllBytes(second));
    }

    [Fact]
    public void Generated_pdfs_go_inside_the_batch_folder_with_the_retiree_name()
    {
        using TempDirectory temp = new();
        PdfReportRetiree retiree = new(Cedula, "JUBILADO COMPLETO", []);

        // S143 y S158: la carpeta de los PDFs sale del resolvedor con la fecha de creación, el mes en letras y el
        // día sin ceros, dentro de la subcarpeta «PDFs» de la raíz.
        string batchFolder = BatchFolderResolver.BatchFolder(temp.Path, new DateTime(2026, 11, 22, 9, 0, 0), "LOT-043");

        PdfReportFileResult result = PdfReportFiles.Write(
            new FakePdfReportBuilder([0x25, 0x50, 0x44, 0x46]),
            retiree,
            2026,
            11,
            batchFolder);

        // S158: la carpeta del lote es la subcarpeta «PDFs» de la raíz de salida, con la estructura del lote.
        string expected = Path.Combine(
            temp.Path,
            "PDFs",
            "2026",
            "NOVIEMBRE",
            "22",
            "LOT-043",
            "JUBILADO COMPLETO.pdf");

        Assert.True(result.Saved);
        Assert.Equal(expected, result.Path);
        Assert.True(File.Exists(expected));
        Assert.Equal(new byte[] { 0x25, 0x50, 0x44, 0x46 }, File.ReadAllBytes(expected));
    }

    [Fact]
    public void Two_retirees_with_the_same_name_get_enumerated_files_without_overwriting()
    {
        using TempDirectory temp = new();
        string batchFolder = BatchFolderResolver.BatchFolder(temp.Path, new DateTime(2026, 11, 22, 9, 0, 0), "LOT-043");

        PdfReportFileResult first = PdfReportFiles.Write(
            new FakePdfReportBuilder([0x25, 0x50, 0x44, 0x46, 0x01]),
            new PdfReportRetiree("1111111", "JUBILADO COMPLETO", []),
            2026,
            11,
            batchFolder);

        PdfReportFileResult second = PdfReportFiles.Write(
            new FakePdfReportBuilder([0x25, 0x50, 0x44, 0x46, 0x02]),
            new PdfReportRetiree("2222222", "JUBILADO COMPLETO", []),
            2026,
            11,
            batchFolder);

        string folder = Path.Combine(temp.Path, "PDFs", "2026", "NOVIEMBRE", "22", "LOT-043");

        Assert.Equal(Path.Combine(folder, "JUBILADO COMPLETO.pdf"), first.Path);
        Assert.Equal(Path.Combine(folder, "JUBILADO COMPLETO (2).pdf"), second.Path);
        Assert.True(File.Exists(first.Path));
        Assert.True(File.Exists(second.Path));
        Assert.Equal(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x01 }, File.ReadAllBytes(first.Path!));
        Assert.Equal(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x02 }, File.ReadAllBytes(second.Path!));
    }
}

/// <summary>Generador de mentira para probar dónde y con qué nombre queda el archivo.</summary>
internal sealed class FakePdfReportBuilder(byte[] payload) : IPdfReportBuilder
{
    public byte[] Build(PdfReportDocument document) => payload;
}
