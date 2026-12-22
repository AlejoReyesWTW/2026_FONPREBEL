using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using Xunit;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// A79 (§3 fase 2 y Anexo C.7): la combinación del grupo termina siempre abarcando exactamente sus filas, venga
/// como venga el archivo. El caso normal es el archivo <b>sin ninguna combinación</b> —el analista no las
/// prepara a mano, las deja como estén—; corregir una combinación chica, grande o ya exacta es el caso
/// defensivo, para cuando el archivo pasó por Excel.
/// </summary>
/// <remarks>
/// Se usan libros reales armados con OpenXml: la BASE y la PLANILLA son dos archivos distintos, como en la
/// corrida de la pantalla, y el plan lo arma la calculadora de verdad. La hoja tiene tres grupos de póliza: uno
/// de cuatro filas (5 a 8), uno de dos (9 y 10) y uno de una sola fila (11).
/// </remarks>
public sealed class MergedGroupRangeTests : IDisposable
{
    private const string BaseSheet = "AGOSTO";
    private const string PlanillaSheet = "AGOSTO 2026";
    private const string BaseFileName = "BASE ASEGURADOS 2026.xlsx";
    private const string FileName = "PLANILLA DE COBROS 2026.xlsx";

    /// <summary>Las dos combinaciones que deja una corrida sana: una por grupo de varias filas.</summary>
    private static readonly string[] Expected = ["I5:I8", "I9:I10"];

    private readonly string _folder;

    /// <summary>Carpeta del lote de la prueba, resuelta por el resolvedor del producto (S143).</summary>
    private string BatchFolder => BatchFolderResolver.BatchFolder(_folder, new DateTime(2026, 8, 8, 10, 0, 0), "LOT-001");
    private readonly string _base;
    private readonly OpenXmlWorkbookReader _reader = new();
    private readonly OpenXmlWorkbookWriter _writer = new();
    private readonly PlanillaFillCalculator _calculator = new();

    public MergedGroupRangeTests()
    {
        _folder = Path.Combine(Path.GetTempPath(), "fonprebel-combinacion-" + Guid.NewGuid().ToString("N"));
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
    /// Los cuatro estados de partida de la combinación del grupo de cuatro filas: sin combinación, más chica,
    /// más grande y exacta. En los cuatro el archivo escrito queda con una combinación por grupo de varias filas
    /// y ninguna se traga la primera fila del grupo vecino (la 9). La exacta no se vuelve a escribir: es la
    /// única en la que la corrida informa una combinación menos.
    /// </summary>
    [Theory]
    [InlineData(new string[0], 2)]
    [InlineData(new[] { "I5:I6" }, 2)]
    [InlineData(new[] { "I5:I11" }, 2)]
    [InlineData(new[] { "I5:I8" }, 1)]
    public void Every_starting_state_ends_with_the_group_merge_covering_exactly_its_rows(
        string[] existingMerges,
        int mergesWritten)
    {
        string path = CreatePlanilla(existingMerges);

        WorkbookWriteResult result = Write(path, out _);

        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));
        Assert.Equal(Expected, Merges(path));
        Assert.Equal(mergesWritten, result.Merged);
        Assert.Empty(result.SkippedMerges);
        Assert.Equal(("(H5+H6+H7+H8)", "3904590"), WorkbookSnapshot.Formula(path, PlanillaSheet, "I5"));
        Assert.Equal(("(H9+H10)", "10000"), WorkbookSnapshot.Formula(path, PlanillaSheet, "I9"));
    }

    /// <summary>
    /// El caso confirmado del analista, como regresión: la PLANILLA trae una combinación de tres filas
    /// (I5:I7) y el grupo tiene cuatro (5 a 8). El archivo escrito queda con I5:I8 y la verificación posterior
    /// pasa.
    /// </summary>
    [Fact]
    public void A_four_row_group_whose_file_merges_three_rows_ends_with_the_four_row_merge()
    {
        string path = CreatePlanilla("I5:I7");

        WorkbookWriteResult result = Write(path, out PlanillaFillPlan plan);

        PlanillaFillMerge merge = Assert.Single(plan.Merges, candidate => candidate.FirstRow == 5);

        Assert.Equal((5, 8, "TOTAL MENSUAL POLIZA"), (merge.FirstRow, merge.LastRow, merge.Header));
        Assert.Contains("I5:I8", Merges(path), StringComparer.Ordinal);
        Assert.DoesNotContain("I5:I7", Merges(path), StringComparer.Ordinal);
        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));
        Assert.Equal(("(H5+H6+H7+H8)", "3904590"), WorkbookSnapshot.Formula(path, PlanillaSheet, "I5"));
    }

    /// <summary>
    /// El caso nuevo del analista: la PLANILLA llega <b>sin ninguna combinación</b>. La corrida crea una por cada
    /// grupo de varias filas, con su fórmula y su resultado en caché, y la verificación posterior pasa.
    /// </summary>
    [Fact]
    public void A_file_with_no_merges_ends_with_one_merge_per_multi_row_group()
    {
        string path = CreatePlanilla();
        Assert.Empty(WorkbookSnapshot.Merges(path, PlanillaSheet));

        WorkbookWriteResult result = Write(path, out _);

        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));
        Assert.Equal(Expected, Merges(path));
        Assert.Equal(2, result.Merged);
        Assert.Equal(("(H5+H6+H7+H8)", "3904590"), WorkbookSnapshot.Formula(path, PlanillaSheet, "I5"));
        Assert.Equal(("(H9+H10)", "10000"), WorkbookSnapshot.Formula(path, PlanillaSheet, "I9"));
    }

    /// <summary>Un grupo de una sola fila no recibe combinación: el Anexo C lo deja sin combinar.</summary>
    [Fact]
    public void A_single_row_group_never_gets_a_merge_invented_for_it()
    {
        string path = CreatePlanilla();

        Write(path, out PlanillaFillPlan plan);

        Assert.DoesNotContain(plan.Merges, merge => merge.FirstRow == 11);
        Assert.DoesNotContain(Merges(path), reference => reference.Contains("I11", StringComparison.Ordinal));
        Assert.Equal(("H11", "1234"), WorkbookSnapshot.Formula(path, PlanillaSheet, "I11"));
    }

    /// <summary>
    /// La verificación no se relaja: un grupo que de verdad no se puede combinar —acá la fila del total está
    /// dentro de una combinación de dos columnas, que corregirla a una sola destruiría— se rechaza como hoy, con
    /// el motivo a la vista y el original byte a byte como estaba.
    /// </summary>
    [Fact]
    public void A_group_that_cannot_be_merged_refuses_the_write_and_leaves_the_original_untouched()
    {
        string path = CreatePlanilla("H5:I8");
        byte[] before = File.ReadAllBytes(path);
        string hashBefore = WorkbookSnapshot.Sha256(path);

        WorkbookSheet source = _reader.ReadSheet(_base, BaseSheet);
        WorkbookSheet target = _reader.ReadSheet(path, PlanillaSheet);
        PlanillaFillPlan plan = _calculator.Build(source, target);

        WorkbookWriteException error = Assert.Throws<WorkbookWriteException>(
            () => _writer.Apply(path, target, plan, BatchFolder));

        Assert.Contains("I5:I8", error.Message, StringComparison.Ordinal);
        Assert.Contains("no abarca exactamente las filas 5 a 8", error.Message, StringComparison.Ordinal);
        Assert.Contains("original quedó como estaba", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(hashBefore, WorkbookSnapshot.Sha256(path));

        // Ni el temporal del escritor ni una combinación a medio corregir: el original se descartó completo.
        Assert.DoesNotContain(
            Directory.GetFiles(_folder).Select(Path.GetFileName),
            name => name!.Contains(".escribiendo-", StringComparison.Ordinal));
        Assert.Equal(["H5:I8"], WorkbookSnapshot.Merges(path, PlanillaSheet));
    }

    /// <summary>Aplica el plan y devuelve el resultado del escritor y el plan que usó.</summary>
    private WorkbookWriteResult Write(string path, out PlanillaFillPlan plan)
    {
        WorkbookSheet source = _reader.ReadSheet(_base, BaseSheet);
        WorkbookSheet target = _reader.ReadSheet(path, PlanillaSheet);
        plan = _calculator.Build(source, target);

        return _writer.Apply(path, target, plan, BatchFolder);
    }

    /// <summary>Combinaciones de la hoja de la PLANILLA, en el orden en que quedaron en el archivo.</summary>
    private static IReadOnlyList<string> Merges(string path) => WorkbookSnapshot.Merges(path, PlanillaSheet);

    /// <summary>Crea la PLANILLA con las combinaciones indicadas; sin ninguna es el caso normal.</summary>
    private string CreatePlanilla(params string[] merges) =>
        WorkbookFile.Create(
            Path.Combine(_folder, FileName),
            SheetPlan
                .With(
                    PlanillaSheet,
                    PolicyRow(5, "15376284", "23147"),
                    PolicyRow(6, "15376284", "23147"),
                    PolicyRow(7, "15376284", "23147"),
                    PolicyRow(8, "15376284", "23147"),
                    PolicyRow(9, "15376284", "23148"),
                    PolicyRow(10, "15376284", "23148"),
                    PolicyRow(11, "87654321", "999"))
                .Merged(merges));

    /// <summary>Fila de póliza de la PLANILLA: cuota y total vacíos, como los deja el analista.</summary>
    private static RowPlan PolicyRow(uint row, string cedula, string poliza) => RowPlan.At(
        row,
        CellPlan.Text("B", cedula),
        CellPlan.Text("F", "CUOTA MENSUAL"),
        CellPlan.Text("G", poliza));

    /// <summary>La BASE: cuatro filas para la primera póliza, dos para la segunda y una para la tercera.</summary>
    private static SheetPlan BasePlan() => SheetPlan.With(
        BaseSheet,
        BaseRow(2, "15376284", "23147", "795060"),
        BaseRow(3, "15376284", "23147", "795060"),
        BaseRow(4, "15376284", "23147", "1114470"),
        BaseRow(5, "15376284", "23147", "1200000"),
        BaseRow(6, "15376284", "23148", "5000"),
        BaseRow(7, "15376284", "23148", "5000"),
        BaseRow(8, "87654321", "999", "1234"));

    /// <summary>Fila de la BASE con lo único que la aplicación lee: cédula, póliza y cuota.</summary>
    private static RowPlan BaseRow(uint row, string cedula, string poliza, string cuota) => RowPlan.At(
        row,
        CellPlan.Text("B", cedula),
        CellPlan.Text("G", poliza),
        CellPlan.Number("H", cuota));
}
