using System.Globalization;
using System.IO;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using Xunit;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// A88 y S62: el orden de los hijos de la hoja es el que exige el esquema de ECMA-376, y <c>mergeCells</c> lleva
/// el <c>count</c> de sus hijos. Excel no avisa: un <c>mergeCells</c> después de <c>phoneticPr</c> le hace abrir
/// el libro como «contenido dañado», repararlo y dejar la hoja vacía. Por eso estas pruebas afirman la
/// <b>posición</b> del elemento y no sólo que exista.
/// </summary>
/// <remarks>
/// El caso de partida es el del analista: un archivo sin ninguna combinación y con los hermanos que el esquema
/// pone después —filtro automático, guía de pronunciación, formato condicional y vínculos—, más el caso de un
/// archivo que ya pasó por Excel y trae <c>mergeCells</c> en el puesto equivocado.
/// </remarks>
public sealed class MergeCellsSchemaOrderTests : IDisposable
{
    private static readonly string[] Expected = ["I5:I8", "I9:I10"];

    private readonly string _folder;

    /// <summary>Carpeta del lote de la prueba, resuelta por el resolvedor del producto (S143).</summary>
    private string BatchFolder => BatchFolderResolver.BatchFolder(_folder, new DateTime(2026, 8, 8, 10, 0, 0), "LOT-001");
    private readonly string _base;
    private readonly OpenXmlWorkbookReader _reader = new();
    private readonly OpenXmlWorkbookWriter _writer = new();
    private readonly PlanillaFillCalculator _calculator = new();

    public MergeCellsSchemaOrderTests()
    {
        _folder = Path.Combine(Path.GetTempPath(), "fonprebel-orden-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        _base = SchemaFixtures.CreateBase(_folder);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>
    /// Una hoja sin <c>mergeCells</c> y con varios grupos recibe el contenedor <b>antes</b> de
    /// <c>phoneticPr</c> y de <c>conditionalFormatting</c>, y <b>después</b> de <c>sheetData</c> y del
    /// <c>autoFilter</c>: el puesto que le toca, no el final de la hoja.
    /// </summary>
    [Fact]
    public void The_new_mergeCells_goes_before_phoneticPr_and_after_sheetData()
    {
        string path = SchemaFixtures.CreatePlanilla(
            _folder,
            (workbookPart, sheetName, worksheet) =>
            {
                SchemaFixtures.AddStyles(workbookPart);
                SchemaFixtures.AppendSchemaSiblings(worksheet);
            });

        WorkbookWriteResult result = Write(path);
        IReadOnlyList<string> order = WorkbookSnapshot.ChildNames(path, SchemaFixtures.PlanillaSheet);

        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));
        Assert.Equal(2, result.Merged);
        Assert.Equal(Expected, WorkbookSnapshot.Merges(path, SchemaFixtures.PlanillaSheet));
        AssertOrder(order, "sheetData", "autoFilter", "mergeCells", "phoneticPr", "conditionalFormatting", "hyperlinks");
    }

    /// <summary>
    /// La hoja que ya traía <c>mergeCells</c> después de <c>phoneticPr</c> lo deja en su puesto, y el formato
    /// condicional y los vínculos conservan su orden relativo.
    /// </summary>
    [Fact]
    public void An_existing_mergeCells_moves_before_phoneticPr_and_the_others_keep_their_order()
    {
        string path = SchemaFixtures.CreatePlanilla(
            _folder,
            (workbookPart, sheetName, worksheet) =>
            {
                SchemaFixtures.AddStyles(workbookPart);
                PhoneticProperties phonetic = new() { FontId = 0, Type = PhoneticValues.Hiragana };
                MergeCells mergeCells = worksheet.GetFirstChild<MergeCells>()!;
                mergeCells.Count = 99;
                worksheet.InsertBefore(phonetic, mergeCells);
                worksheet.Append(SchemaFixtures.ConditionalFormattingOf("I5:I11"));
                worksheet.Append(new Hyperlinks(new Hyperlink { Reference = "A1", Location = "AGOSTO 2026!A1" }));
            },
            Expected);

        WorkbookWriteResult result = Write(path);
        IReadOnlyList<string> order = WorkbookSnapshot.ChildNames(path, SchemaFixtures.PlanillaSheet);

        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));
        Assert.Equal(0, result.Merged);
        AssertOrder(order, "sheetData", "mergeCells", "phoneticPr", "conditionalFormatting", "hyperlinks");

        // El archivo traía count=99: se recalcula aunque la combinación ya fuera la del plan.
        AssertCountMatchesTheChildren(path);
    }

    /// <summary>
    /// Un archivo que ya trae los hermanos de antes —<c>sheetPr</c>, <c>dimension</c> y <c>cols</c>— no recibe el
    /// contenedor antes de ellos: va después de <c>cols</c> y de <c>sheetData</c>, y antes de <c>phoneticPr</c>.
    /// </summary>
    [Fact]
    public void The_new_mergeCells_never_lands_before_dimension_or_cols()
    {
        string path = SchemaFixtures.CreatePlanilla(
            _folder,
            (workbookPart, sheetName, worksheet) =>
            {
                SchemaFixtures.AddStyles(workbookPart);
                worksheet.InsertAt(new SheetProperties(), 0);
                worksheet.InsertAt(new SheetDimension { Reference = "A1:I11" }, 1);
                worksheet.InsertAt(
                    new Columns(new Column { Min = 1, Max = 9, Width = 12, CustomWidth = true }),
                    2);
                SchemaFixtures.AppendSchemaSiblings(worksheet);
            });

        WorkbookWriteResult result = Write(path);
        IReadOnlyList<string> order = WorkbookSnapshot.ChildNames(path, SchemaFixtures.PlanillaSheet);

        Assert.True(result.Verification!.Succeeded, string.Join(" ", result.Verification.Failures));
        AssertOrder(
            order,
            "sheetPr",
            "dimension",
            "cols",
            "sheetData",
            "autoFilter",
            "mergeCells",
            "phoneticPr");
    }

    /// <summary>El <c>count</c> aparece al crear las combinaciones y es el número de hijos que quedan.</summary>
    [Fact]
    public void The_count_is_the_number_of_mergeCell_children_after_creating_merges()
    {
        string path = SchemaFixtures.CreatePlanilla(_folder, decorate: null);

        Write(path);

        Assert.Equal(Expected, WorkbookSnapshot.Merges(path, SchemaFixtures.PlanillaSheet));
        AssertCountMatchesTheChildren(path);
    }

    /// <summary>
    /// El <c>count</c> se recalcula al quitar la combinación que se reemplaza: el archivo traía una combinación
    /// de dos filas y sin <c>count</c>, y queda con una por grupo y el número al día.
    /// </summary>
    [Fact]
    public void The_count_is_the_number_of_mergeCell_children_after_removing_merges()
    {
        string path = SchemaFixtures.CreatePlanilla(_folder, decorate: null, "I5:I6");

        Write(path);

        Assert.Equal(Expected, WorkbookSnapshot.Merges(path, SchemaFixtures.PlanillaSheet));
        AssertCountMatchesTheChildren(path);
    }

    /// <summary>Aplica el plan sobre la PLANILLA y devuelve lo que hizo el escritor.</summary>
    private WorkbookWriteResult Write(string path)
    {
        WorkbookSheet target = _reader.ReadSheet(path, SchemaFixtures.PlanillaSheet);
        PlanillaFillPlan plan = _calculator.Build(_reader.ReadSheet(_base, SchemaFixtures.BaseSheet), target);

        return _writer.Apply(path, target, plan, BatchFolder);
    }

    /// <summary>El <c>count</c> declarado y el número de hijos que tiene el contenedor en el archivo escrito.</summary>
    private static void AssertCountMatchesTheChildren(string path)
    {
        int children = WorkbookSnapshot.Merges(path, SchemaFixtures.PlanillaSheet).Count;
        string? count = WorkbookSnapshot.MergeCellsCount(path, SchemaFixtures.PlanillaSheet);

        Assert.NotNull(count);
        Assert.Equal(children, int.Parse(count!, CultureInfo.InvariantCulture));
    }

    /// <summary>Afirma que los elementos nombrados aparecen en ese orden entre los hijos de la hoja.</summary>
    private static void AssertOrder(IReadOnlyList<string> order, params string[] expected)
    {
        for (int index = 0; index < expected.Length; index++)
        {
            Assert.True(order.Contains(expected[index]), $"La hoja no tiene «{expected[index]}»: {string.Join(", ", order)}.");
        }

        for (int index = 0; index < expected.Length - 1; index++)
        {
            int current = order.ToList().IndexOf(expected[index]);
            int following = order.ToList().IndexOf(expected[index + 1]);

            Assert.True(
                current < following,
                $"«{expected[index]}» tiene que ir antes de «{expected[index + 1]}», pero quedó así: {string.Join(", ", order)}.");
        }
    }
}
