using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using Xunit;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// S55 (A65): un grupo con incongruencia se deja intacto y el resto se escribe; la corrida no se detiene. El
/// grupo intacto queda celda por celda como estaba —sin cuota, sin total y sin combinación—, y la escritura
/// pasa por el respaldo verificado, el temporal y la verificación posterior como cualquier otra.
/// </summary>
/// <remarks>
/// Se usan libros reales armados con OpenXml: la BASE y la PLANILLA son dos archivos distintos, como en la
/// corrida de la pantalla, y el plan lo arma la calculadora de verdad, no un doble.
/// </remarks>
public sealed class PlanillaPartialWriteTests : IDisposable
{
    private const string BaseSheet = "AGOSTO";
    private const string PlanillaSheet = "AGOSTO 2026";
    private const string FileName = "PLANILLA DE COBROS 2026.xlsx";

    /// <summary>Celdas que el plan escribe y que antes no existían en la hoja.</summary>
    private static readonly string[] PlannedReferences = ["H5", "H6", "H7", "I5", "H10", "H11", "I10"];

    private readonly string _folder;

    /// <summary>Carpeta del lote de la prueba, resuelta por el resolvedor del producto (S143).</summary>
    private string BatchFolder => BatchFolderResolver.BatchFolder(_folder, new DateTime(2026, 8, 8, 10, 0, 0), "LOT-001");
    private readonly OpenXmlWorkbookReader _reader = new();
    private readonly OpenXmlWorkbookWriter _writer = new();
    private readonly PlanillaFillCalculator _calculator = new();

    public PlanillaPartialWriteTests()
    {
        _folder = Path.Combine(Path.GetTempPath(), "fonprebel-parcial-" + Guid.NewGuid().ToString("N"));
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
    /// El caso de S55 con tres grupos: el del medio trae en la PLANILLA un valor distinto al de la BASE. Se
    /// escriben los dos sanos —cuotas, total con su fórmula y combinación— y el grupo del medio queda idéntico,
    /// sin total escrito y sin combinación nueva.
    /// </summary>
    [Fact]
    public void A_conflicted_group_is_left_intact_while_the_healthy_groups_are_written()
    {
        (string basePath, string planillaPath) = CreateBooks();

        WorkbookSheet source = _reader.ReadSheet(basePath, BaseSheet);
        WorkbookSheet target = _reader.ReadSheet(planillaPath, PlanillaSheet);
        PlanillaFillPlan plan = _calculator.Build(source, target);

        // El cálculo ya dejó el grupo del medio fuera del plan: dos grupos sanos y uno intacto.
        PlanillaFillUntouchedGroup untouched = Assert.Single(plan.UntouchedGroups);
        Assert.Equal((8, "15376284", "23148"), (untouched.FirstRow, untouched.Cedula, untouched.Poliza));
        Assert.Equal(3, plan.Groups);
        Assert.Equal(2, plan.CompletedGroups);
        Assert.Single(plan.Conflicts);

        IReadOnlyDictionary<string, string> before = WorkbookSnapshot.Cells(planillaPath, PlanillaSheet);

        WorkbookWriteResult result = _writer.Apply(planillaPath, target, plan, BatchFolder);

        Assert.NotNull(result.Backup);
        Assert.NotNull(result.Verification);
        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));

        IReadOnlyDictionary<string, string> after = WorkbookSnapshot.Cells(planillaPath, PlanillaSheet);

        // El grupo con conflicto quedó idéntico celda por celda: su cuota no se tocó y no se le creó el total.
        Assert.Equal(before["H8"], after["H8"]);
        Assert.False(after.ContainsKey("I8"), "Se escribió el total de un grupo que debía quedar intacto.");
        Assert.False(after.ContainsKey("H9"), "Se escribió una cuota de un grupo que debía quedar intacto.");

        IReadOnlyList<string> merges = WorkbookSnapshot.Merges(planillaPath, PlanillaSheet);
        Assert.DoesNotContain("I8:I9", merges);

        // Los dos grupos sanos quedaron completos, con su total en fórmula y su combinación.
        Assert.Equal("795060", RowValue(planillaPath, 5));
        Assert.Equal("1114470", RowValue(planillaPath, 7));
        Assert.Equal("1000", RowValue(planillaPath, 10));
        Assert.Equal("2000", RowValue(planillaPath, 11));
        Assert.Equal(("(H5+H6+H7)", "2704590"), WorkbookSnapshot.Formula(planillaPath, PlanillaSheet, "I5"));
        Assert.Equal(("(H10+H11)", "3000"), WorkbookSnapshot.Formula(planillaPath, PlanillaSheet, "I10"));
        Assert.Contains("I5:I7", merges);
        Assert.Contains("I10:I11", merges);

        // Y nada más cambió: la fila de concepto intacta y ninguna otra celda de la hoja distinta.
        foreach ((string reference, string stored) in before)
        {
            if (PlannedReferences.Contains(reference, StringComparer.Ordinal))
            {
                continue;
            }

            Assert.Equal(stored, after[reference]);
        }

        Assert.Equal(before.Count + PlannedReferences.Length, after.Count);
    }

    /// <summary>
    /// El guardián del escritor sigue negándose cuando el plan está bloqueado por columnas faltantes: sin
    /// columnas no hay nada que escribir y el original no se toca.
    /// </summary>
    [Fact]
    public void A_plan_blocked_by_missing_columns_is_never_written()
    {
        (_, string planillaPath) = CreateBooks();

        WorkbookSheet target = _reader.ReadSheet(planillaPath, PlanillaSheet);

        PlanillaFillPlan blocked = PlanillaFillPlan.Blocked(
            [$"A la PLANILLA (hoja «{PlanillaSheet}») le faltan columnas: TOTAL MENSUAL POLIZA"]);

        string hashBefore = WorkbookSnapshot.Sha256(planillaPath);

        WorkbookWriteException error = Assert.Throws<WorkbookWriteException>(
            () => _writer.Apply(planillaPath, target, blocked, BatchFolder));

        Assert.Contains("columnas", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(hashBefore, WorkbookSnapshot.Sha256(planillaPath));
        Assert.False(Directory.Exists(BatchFolder));
    }

    /// <summary>La BASE y la PLANILLA en la carpeta de trabajo: dos archivos, como en la corrida real.</summary>
    private (string BasePath, string PlanillaPath) CreateBooks() =>
        (
            WorkbookFile.Create(Path.Combine(_folder, "BASE ASEGURADOS 2026.xlsx"), BasePlan()),
            WorkbookFile.Create(Path.Combine(_folder, FileName), PlanillaPlan()));

    /// <summary>La cuota escrita en la fila indicada del archivo, leída con el lector del producto.</summary>
    private string RowValue(string path, int rowNumber)
    {
        WorkbookSheet sheet = _reader.ReadSheet(path, PlanillaSheet);

        return sheet.Rows.First(row => row.RowNumber == rowNumber).Value("CUOTA MENSUAL");
    }

    /// <summary>
    /// La BASE: los tres grupos. El del medio tiene dos filas con el mismo valor; la PLANILLA dice otra cosa,
    /// que es la incongruencia que deja ese grupo intacto.
    /// </summary>
    private static SheetPlan BasePlan() => SheetPlan.With(
        BaseSheet,
        BaseRow(2, "15376284", "23147", "795060"),
        BaseRow(3, "15376284", "23147", "795060"),
        BaseRow(4, "15376284", "23147", "1114470"),
        BaseRow(5, "15376284", "23148", "5000"),
        BaseRow(6, "15376284", "23148", "5000"),
        BaseRow(7, "87654321", "777", "1000"),
        BaseRow(8, "87654321", "777", "2000"));

    /// <summary>Fila de la BASE con lo único que la aplicación lee: cédula, póliza y cuota.</summary>
    private static RowPlan BaseRow(uint row, string cedula, string poliza, string cuota) => RowPlan.At(
        row,
        CellPlan.Text("B", cedula),
        CellPlan.Text("G", poliza),
        CellPlan.Number("H", cuota));

    /// <summary>La PLANILLA: la fila de concepto y los tres grupos de póliza, con las cuotas por escribir.</summary>
    private static SheetPlan PlanillaPlan() => SheetPlan.With(
        PlanillaSheet,
        ConceptRow(),
        PolicyRow(5, "15376284", "23147"),
        PolicyRow(6, "15376284", "23147"),
        PolicyRow(7, "15376284", "23147"),
        PolicyRow(8, "15376284", "23148", "999999"),
        PolicyRow(9, "15376284", "23148"),
        PolicyRow(10, "87654321", "777"),
        PolicyRow(11, "87654321", "777"));

    /// <summary>La fila de concepto: no tiene póliza y no se toca nunca.</summary>
    private static RowPlan ConceptRow() => RowPlan.At(
        4,
        CellPlan.Text("B", "15376284"),
        CellPlan.Text("F", "CUOTA ADMINISTRACION"),
        CellPlan.Number("H", "1000"));

    /// <summary>Fila de póliza: la cuota viene vacía salvo en el grupo que trae el valor en conflicto.</summary>
    private static RowPlan PolicyRow(uint row, string cedula, string poliza, string? cuota = null)
    {
        RowPlan planned = RowPlan.At(
            row,
            CellPlan.Text("B", cedula),
            CellPlan.Text("F", "CUOTA MENSUAL"),
            CellPlan.Text("G", poliza));

        return cuota is null ? planned : RowPlan.At(row, [.. planned.Cells, CellPlan.Number("H", cuota)]);
    }
}
