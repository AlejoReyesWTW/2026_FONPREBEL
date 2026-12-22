using System.Globalization;
using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using Xunit;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// S64/A85 (§3 fase 2, paso TOTAL MENSUAL POLIZA): un grupo que se escribe lleva siempre su total como fórmula
/// con su resultado en caché, aunque la celda ya tuviera el número correcto escrito como valor; un grupo que no
/// se escribe no se toca, ni su total ni sus celdas.
/// </summary>
/// <remarks>
/// Se usan libros reales armados con OpenXml: la BASE y la PLANILLA son dos archivos distintos, como en la
/// corrida de la pantalla, y el plan lo arma la calculadora de verdad. El grupo de tres filas vale
/// 795060 + 795060 + 1114470 = 2704590, el ejemplo del Anexo C.
/// </remarks>
public sealed class GroupTotalFormulaTests : IDisposable
{
    private const string BaseSheet = "AGOSTO";
    private const string PlanillaSheet = "AGOSTO 2026";
    private const string BaseFileName = "BASE ASEGURADOS 2026.xlsx";
    private const string FileName = "PLANILLA DE COBROS 2026.xlsx";

    /// <summary>La suma del grupo de tres filas, como la guarda Excel: sin separadores ni coma decimal.</summary>
    private const string GroupTotal = "2704590";

    private readonly string _folder;

    /// <summary>Carpeta del lote de la prueba, resuelta por el resolvedor del producto (S143).</summary>
    private string BatchFolder => BatchFolderResolver.BatchFolder(_folder, new DateTime(2026, 8, 8, 10, 0, 0), "LOT-001");
    private readonly string _base;
    private readonly OpenXmlWorkbookReader _reader = new();
    private readonly OpenXmlWorkbookWriter _writer = new();
    private readonly PlanillaFillCalculator _calculator = new();

    public GroupTotalFormulaTests()
    {
        _folder = Path.Combine(Path.GetTempPath(), "fonprebel-total-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        _base = WorkbookFile.Create(Path.Combine(_folder, BaseFileName), BasePlan());
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>
    /// A85: el grupo se escribe porque le faltan las cuotas, y su total ya trae el número correcto como valor
    /// suelto. La corrida lo deja como fórmula con ese mismo resultado en caché, en la celda combinada del grupo.
    /// </summary>
    [Fact]
    public void A_written_group_turns_a_correct_literal_total_into_the_formula_with_its_cached_result()
    {
        string path = WorkbookFile.Create(
            Path.Combine(_folder, FileName),
            Planilla(
                PolicyRow(5, "15376284", "23147", total: GroupTotal),
                PolicyRow(6, "15376284", "23147"),
                PolicyRow(7, "15376284", "23147")));

        PlanillaFillPlan plan = Build(path, out WorkbookWriteResult result);

        // El plan lleva el total del grupo aunque el valor ya fuera el correcto: por eso la celda se escribe.
        Assert.Equal(GroupTotal, Assert.Single(plan.Totals).Value);
        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));

        Assert.Equal(("(H5+H6+H7)", GroupTotal), WorkbookSnapshot.Formula(path, PlanillaSheet, "I5"));
        Assert.Contains("I5:I7", WorkbookSnapshot.Merges(path, PlanillaSheet), StringComparer.Ordinal);
    }

    /// <summary>
    /// A85: el grupo no tiene nada que cambiar —ni cuota ni total—, así que no se escribe y su total queda
    /// idéntico celda por celda: no entra al plan y el archivo no lo cuenta como celda cambiada.
    /// </summary>
    [Fact]
    public void A_group_with_nothing_to_change_keeps_its_total_untouched()
    {
        string path = WorkbookFile.Create(
            Path.Combine(_folder, FileName),
            Planilla(
                PolicyRow(5, "15376284", "23147", cuota: "795060", total: GroupTotal),
                PolicyRow(6, "15376284", "23147", cuota: "795060"),
                PolicyRow(7, "15376284", "23147", cuota: "1114470")));

        IReadOnlyDictionary<string, string> before = WorkbookSnapshot.Cells(path, PlanillaSheet);
        IReadOnlyList<string> mergesBefore = WorkbookSnapshot.Merges(path, PlanillaSheet);

        PlanillaFillPlan plan = Build(path, out WorkbookWriteResult result);

        Assert.False(plan.HasWork);
        Assert.Empty(plan.Values);
        Assert.Empty(plan.Totals);
        Assert.Empty(plan.Merges);
        Assert.Empty(plan.UntouchedGroups);
        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));

        IReadOnlyDictionary<string, string> after = WorkbookSnapshot.Cells(path, PlanillaSheet);

        Assert.Equal(before["I5"], after["I5"]);
        Assert.Equal(before, after);
        Assert.Empty(ChangedReferences(before, after));
        Assert.Equal(mergesBefore, WorkbookSnapshot.Merges(path, PlanillaSheet));
    }

    /// <summary>
    /// A85: el total ya era la fórmula correcta, pero con el resultado en caché que dejó Excel en coma flotante.
    /// Como la cuota del grupo cambia, el grupo se escribe y la fórmula se vuelve a escribir con el resultado en
    /// caché de la suma decimal del plan.
    /// </summary>
    [Fact]
    public void A_written_group_rewrites_the_total_formula_it_already_had()
    {
        string path = WorkbookFile.Create(
            Path.Combine(_folder, FileName),
            Planilla(
                PolicyRow(5, "15376284", "23147", totalFormula: "(H5+H6+H7)", cached: "2704590.0000004"),
                PolicyRow(6, "15376284", "23147"),
                PolicyRow(7, "15376284", "23147")).Merged("I5:I7"));

        PlanillaFillPlan plan = Build(path, out WorkbookWriteResult result);

        Assert.Equal(GroupTotal, Assert.Single(plan.Totals).Value);
        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));

        Assert.Equal(("(H5+H6+H7)", GroupTotal), WorkbookSnapshot.Formula(path, PlanillaSheet, "I5"));
        Assert.Equal(["I5:I7"], WorkbookSnapshot.Merges(path, PlanillaSheet));
    }

    /// <summary>
    /// Anexo C.7 y A85: la fórmula de un grupo de tres filas cubre sus tres filas y la de un grupo de una fila
    /// lleva la cuota de esa fila; el resultado en caché es la suma, dentro de la tolerancia de importes.
    /// </summary>
    [Fact]
    public void The_written_formula_covers_exactly_the_rows_of_its_group()
    {
        string path = WorkbookFile.Create(
            Path.Combine(_folder, FileName),
            Planilla(
                PolicyRow(5, "15376284", "23147", total: GroupTotal),
                PolicyRow(6, "15376284", "23147"),
                PolicyRow(7, "15376284", "23147"),
                PolicyRow(10, "87654321", "999", total: "1234")));

        Build(path, out WorkbookWriteResult result);

        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));

        (string threeRows, string threeCached) = WorkbookSnapshot.Formula(path, PlanillaSheet, "I5");
        (string oneRow, string oneCached) = WorkbookSnapshot.Formula(path, PlanillaSheet, "I10");

        Assert.Equal("(H5+H6+H7)", threeRows);
        Assert.Equal("H10", oneRow);
        AssertWithinTolerance("2704590", threeCached);
        AssertWithinTolerance("1234", oneCached);

        IReadOnlyList<string> merges = WorkbookSnapshot.Merges(path, PlanillaSheet);
        Assert.Contains("I5:I7", merges, StringComparer.Ordinal);
        Assert.DoesNotContain("I10:I10", merges, StringComparer.Ordinal);
    }

    /// <summary>
    /// A85: la regla se hace cumplir después de la escritura, no sólo al armar el plan. Un archivo escrito donde
    /// el total de un grupo quedó como número suelto —sin fórmula— no pasa la verificación posterior.
    /// </summary>
    [Fact]
    public void The_verifier_rejects_a_written_group_whose_total_stayed_a_literal()
    {
        string original = WorkbookFile.Create(
            Path.Combine(_folder, "ORIGINAL " + FileName),
            Planilla(
                PolicyRow(5, "15376284", "23147"),
                PolicyRow(6, "15376284", "23147"),
                PolicyRow(7, "15376284", "23147")));

        string written = WorkbookFile.Create(
            Path.Combine(_folder, "ESCRITO " + FileName),
            Planilla(
                PolicyRow(5, "15376284", "23147", cuota: "795060", total: GroupTotal),
                PolicyRow(6, "15376284", "23147", cuota: "795060"),
                PolicyRow(7, "15376284", "23147", cuota: "1114470")).Merged("I5:I7"));

        WorkbookSheet source = _reader.ReadSheet(_base, BaseSheet);
        WorkbookSheet target = _reader.ReadSheet(original, PlanillaSheet);
        PlanillaFillPlan plan = _calculator.Build(source, target);
        Assert.Equal(GroupTotal, Assert.Single(plan.Totals).Value);

        WorkbookVerification verification = new OpenXmlWorkbookWriteVerifier()
            .Verify(written, original, target, plan);

        Assert.False(verification.Succeeded);
        string failure = Assert.Single(verification.Failures);
        Assert.Contains("I5", failure, StringComparison.Ordinal);
        Assert.Contains("fórmula planeada", failure, StringComparison.Ordinal);
        Assert.Contains("(H5+H6+H7)", failure, StringComparison.Ordinal);
    }

    /// <summary>Arma el plan con la calculadora de verdad, escribe y devuelve el plan que se aplicó.</summary>
    private PlanillaFillPlan Build(string path, out WorkbookWriteResult result)
    {
        WorkbookSheet source = _reader.ReadSheet(_base, BaseSheet);
        WorkbookSheet target = _reader.ReadSheet(path, PlanillaSheet);
        PlanillaFillPlan plan = _calculator.Build(source, target);
        result = _writer.Apply(path, target, plan, BatchFolder);

        return plan;
    }

    /// <summary>Referencias cuya celda guardada cambió entre las dos lecturas, en orden.</summary>
    private static IReadOnlyList<string> ChangedReferences(
        IReadOnlyDictionary<string, string> before,
        IReadOnlyDictionary<string, string> after) =>
        [
            .. before.Keys
                .Union(after.Keys, StringComparer.Ordinal)
                .Where(reference => !before.TryGetValue(reference, out string? stored) ||
                                    !after.TryGetValue(reference, out string? now) ||
                                    !string.Equals(stored, now, StringComparison.Ordinal))
                .OrderBy(reference => reference, StringComparer.Ordinal),
        ];

    /// <summary>El resultado en caché es la suma, con la misma tolerancia que usa la comparación de importes.</summary>
    private static void AssertWithinTolerance(string expected, string cached)
    {
        Assert.True(
            decimal.TryParse(cached, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal actual),
            $"El resultado en caché «{cached}» no es un número.");

        Assert.True(
            Math.Abs(actual - decimal.Parse(expected, CultureInfo.InvariantCulture)) <= AmountText.Tolerance,
            $"El resultado en caché «{cached}» no coincide con la suma {expected}.");
    }

    /// <summary>La PLANILLA con una sola hoja, la de la corrida.</summary>
    private static SheetPlan Planilla(params RowPlan[] rows) => SheetPlan.With(PlanillaSheet, rows);

    /// <summary>
    /// Fila de póliza de la PLANILLA: la cuota y el total llegan vacíos salvo que la prueba escriba el valor que
    /// el archivo real ya trae.
    /// </summary>
    private static RowPlan PolicyRow(
        uint row,
        string cedula,
        string poliza,
        string? cuota = null,
        string? total = null,
        string? totalFormula = null,
        string? cached = null)
    {
        List<CellPlan> cells =
        [
            CellPlan.Text("B", cedula),
            CellPlan.Text("F", "CUOTA MENSUAL"),
            CellPlan.Text("G", poliza),
        ];

        if (cuota is not null)
        {
            cells.Add(CellPlan.Number("H", cuota));
        }

        if (total is not null)
        {
            cells.Add(CellPlan.Number("I", total));
        }

        if (totalFormula is not null)
        {
            cells.Add(CellPlan.Formula("I", totalFormula, cached ?? "0"));
        }

        return RowPlan.At(row, [.. cells]);
    }

    /// <summary>La BASE: el grupo de tres filas y la póliza de una sola fila.</summary>
    private static SheetPlan BasePlan() => SheetPlan.With(
        BaseSheet,
        BaseRow(2, "15376284", "23147", "795060"),
        BaseRow(3, "15376284", "23147", "795060"),
        BaseRow(4, "15376284", "23147", "1114470"),
        BaseRow(5, "87654321", "999", "1234"));

    /// <summary>Fila de la BASE con lo único que la aplicación lee: cédula, póliza y cuota.</summary>
    private static RowPlan BaseRow(uint row, string cedula, string poliza, string cuota) => RowPlan.At(
        row,
        CellPlan.Text("B", cedula),
        CellPlan.Text("G", poliza),
        CellPlan.Number("H", cuota));
}
