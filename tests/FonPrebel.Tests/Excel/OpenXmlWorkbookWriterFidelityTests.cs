using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using Xunit;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// A33 y Anexo H.2: prueba de fidelidad del escritor sobre un libro real —hojas, fórmulas, combinaciones y
/// celdas que no estaban en el plan—. Es la prueba que tiene que fallar si el escritor regresa a reconstruir
/// el libro o a tocar de más.
/// </summary>
public sealed class OpenXmlWorkbookWriterFidelityTests : IDisposable
{
    private readonly string _folder;

    /// <summary>Carpeta del lote de la prueba, resuelta por el resolvedor del producto (S143).</summary>
    private string BatchFolder => BatchFolderResolver.BatchFolder(_folder, new DateTime(2026, 8, 8, 10, 0, 0), "LOT-001");
    private readonly OpenXmlWorkbookReader _reader = new();
    private readonly OpenXmlWorkbookWriter _writer = new();

    public OpenXmlWorkbookWriterFidelityTests()
    {
        _folder = Path.Combine(Path.GetTempPath(), "fonprebel-fidelidad-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>
    /// Lo planeado queda escrito y verificado, y todo lo demás —las dos hojas, la fórmula que ya existía con su
    /// resultado en caché, la combinación que ya existía y cada celda de concepto— queda idéntico.
    /// </summary>
    [Fact]
    public void The_write_preserves_the_sheets_the_formulas_the_merges_and_every_untouched_cell()
    {
        string path = PlanillaSample.Create(_folder);
        IReadOnlyDictionary<string, string> editedBefore = WorkbookSnapshot.Cells(path, PlanillaSample.SheetName);
        IReadOnlyDictionary<string, string> otherBefore = WorkbookSnapshot.Cells(path, PlanillaSample.OtherSheet);

        _writer.Apply(path, _reader.ReadSheet(path, PlanillaSample.SheetName), PlanillaSample.Plan(), BatchFolder);

        Assert.Equal([PlanillaSample.SheetName, PlanillaSample.OtherSheet], WorkbookSnapshot.SheetNames(path));

        // La hoja que el plan no toca queda idéntica, celda por celda.
        Assert.Equal(
            otherBefore.OrderBy(cell => cell.Key, StringComparer.Ordinal),
            WorkbookSnapshot.Cells(path, PlanillaSample.OtherSheet)
                .OrderBy(cell => cell.Key, StringComparer.Ordinal));

        // Las celdas de la hoja editada que no estaban en el plan quedan idénticas.
        IReadOnlyDictionary<string, string> editedAfter = WorkbookSnapshot.Cells(path, PlanillaSample.SheetName);
        string[] planned = ["H5", "H6", "H7", "I5"];

        foreach ((string reference, string stored) in editedBefore)
        {
            if (planned.Contains(reference, StringComparer.Ordinal))
            {
                continue;
            }

            Assert.True(editedAfter.ContainsKey(reference), $"La celda {reference} desapareció.");
            Assert.Equal(stored, editedAfter[reference]);
        }

        Assert.Equal(editedBefore.Count + planned.Length, editedAfter.Count);

        // La fórmula que ya existía conserva su texto y su resultado en caché.
        Assert.Equal(
            (PlanillaSample.ExistingFormula, PlanillaSample.ExistingFormulaCached),
            WorkbookSnapshot.Formula(path, PlanillaSample.SheetName, PlanillaSample.ExistingFormulaCell));

        // Las combinaciones: la que ya existía sigue y se agregó solo la del grupo.
        IReadOnlyList<string> merges = WorkbookSnapshot.Merges(path, PlanillaSample.SheetName);
        Assert.Contains(PlanillaSample.ExistingMerge, merges);
        Assert.Contains("I5:I7", merges);
        Assert.Equal(2, merges.Count);

        // Lo planeado: las tres cuotas, el total como fórmula con su resultado en caché y la combinación.
        WorkbookSheet written = _reader.ReadSheet(path, PlanillaSample.SheetName);
        Dictionary<int, WorkbookRow> rows = written.Rows.ToDictionary(row => row.RowNumber);

        Assert.Equal("795060", rows[5].Value("CUOTA MENSUAL"));
        Assert.Equal("795060", rows[6].Value("CUOTA MENSUAL"));
        Assert.Equal("1114470", rows[7].Value("CUOTA MENSUAL"));
        Assert.Equal("2704590", rows[5].Value("TOTAL MENSUAL POLIZA"));
        Assert.Equal(("(H5+H6+H7)", "2704590"), WorkbookSnapshot.Formula(path, PlanillaSample.SheetName, "I5"));
    }

    /// <summary>Anexo C.7: un grupo de una sola fila lleva el total como la cuota de su propia fila, sin combinar.</summary>
    [Fact]
    public void A_group_of_one_row_gets_its_own_formula_and_no_merge()
    {
        string path = PlanillaSample.Create(_folder);
        WorkbookSheet target = _reader.ReadSheet(path, PlanillaSample.SheetName);

        PlanillaFillPlan plan = new(
            [new PlanillaFillValue(5, "CUOTA MENSUAL", "795060")],
            [new PlanillaFillValue(5, "TOTAL MENSUAL POLIZA", "795060")],
            [],
            [],
            [],
            []);

        _writer.Apply(path, target, plan, BatchFolder);

        Assert.Equal(("H5", "795060"), WorkbookSnapshot.Formula(path, PlanillaSample.SheetName, "I5"));
        Assert.Equal([PlanillaSample.ExistingMerge], WorkbookSnapshot.Merges(path, PlanillaSample.SheetName));
    }

    /// <summary>
    /// Anexo H.6: correr el proceso dos veces sobre la misma hoja no duplica valores ni vuelve a combinar.
    /// </summary>
    [Fact]
    public void A_second_write_does_not_duplicate_values_or_merges()
    {
        string path = PlanillaSample.Create(_folder);
        _writer.Apply(path, _reader.ReadSheet(path, PlanillaSample.SheetName), PlanillaSample.Plan(), BatchFolder);

        IReadOnlyDictionary<string, string> afterFirst = WorkbookSnapshot.Cells(path, PlanillaSample.SheetName);

        _writer.Apply(path, _reader.ReadSheet(path, PlanillaSample.SheetName), PlanillaSample.Plan(), BatchFolder);

        IReadOnlyDictionary<string, string> afterSecond = WorkbookSnapshot.Cells(path, PlanillaSample.SheetName);

        Assert.Equal(
            afterFirst.OrderBy(cell => cell.Key, StringComparer.Ordinal),
            afterSecond.OrderBy(cell => cell.Key, StringComparer.Ordinal));
        Assert.Equal(2, WorkbookSnapshot.Merges(path, PlanillaSample.SheetName).Count);
    }
}
