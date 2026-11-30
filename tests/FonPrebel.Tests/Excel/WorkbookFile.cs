using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// Libros de Excel reales armados por la prueba con OpenXml (A33): el repositorio no guarda binarios y cada
/// prueba construye el libro que necesita, con sus fórmulas, combinaciones y celdas que no se deben tocar.
/// </summary>
internal static class WorkbookFile
{
    /// <summary>Encabezados reales de la PLANILLA y de la BASE (Anexos A y B).</summary>
    internal static readonly string[] Headers =
    [
        "RAMO", "CEDULA ASOCIADO", "NOMBRE ASOCIADO", "RIESGO ASEGURADO", "COMPAÑÍA",
        "CONCEPTO", "# PÓLIZA", "CUOTA MENSUAL", "TOTAL MENSUAL POLIZA",
    ];

    /// <summary>Crea el libro en la ruta indicada con las hojas y filas descritas.</summary>
    internal static string Create(string path, params SheetPlan[] sheets) => Create(path, decorate: null, sheets);

    /// <summary>
    /// Crea el libro y deja que la prueba ajuste cada hoja después de armarla: sirve para los hermanos de la
    /// hoja que van después de <c>mergeCells</c> y para dejar el elemento en el puesto equivocado a propósito.
    /// </summary>
    internal static string Create(string path, Action<WorkbookPart, string, Worksheet>? decorate, params SheetPlan[] sheets)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        WorkbookPart workbookPart = document.AddWorkbookPart();
        workbookPart.Workbook = new Workbook();
        Sheets collection = workbookPart.Workbook.AppendChild(new Sheets());
        uint sheetId = 1;

        foreach (SheetPlan sheet in sheets)
        {
            WorksheetPart worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            SheetData data = new();

            uint rowIndex = 1;
            data.Append(RowOf(1, Headers.Select((header, position) => CellPlan.Text(Column(position + 1), header))));

            foreach (RowPlan row in sheet.Rows)
            {
                rowIndex = row.Index;
                data.Append(RowOf(rowIndex, row.Cells));
            }

            worksheetPart.Worksheet = new Worksheet(data);

            if (sheet.Merges.Count > 0)
            {
                MergeCells merges = new();

                foreach (string reference in sheet.Merges)
                {
                    merges.Append(new MergeCell { Reference = reference });
                }

                worksheetPart.Worksheet.Append(merges);
            }

            decorate?.Invoke(workbookPart, sheet.Name, worksheetPart.Worksheet);

            collection.Append(new Sheet
            {
                Id = workbookPart.GetIdOfPart(worksheetPart),
                SheetId = sheetId++,
                Name = sheet.Name,
            });
        }

        workbookPart.Workbook.Save();

        return path;
    }

    /// <summary>Letra de la columna a partir de su número, empezando en A = 1.</summary>
    internal static string Column(int number)
    {
        string column = string.Empty;
        int value = number;

        while (value > 0)
        {
            int remainder = (value - 1) % 26;
            column = (char)('A' + remainder) + column;
            value = (value - 1) / 26;
        }

        return column;
    }

    private static Row RowOf(uint rowIndex, IEnumerable<CellPlan> cells)
    {
        Row row = new() { RowIndex = rowIndex };

        foreach (CellPlan cell in cells)
        {
            row.Append(CellOf(cell.Column + rowIndex.ToString(CultureInfo.InvariantCulture), cell));
        }

        return row;
    }

    private static Cell CellOf(string reference, CellPlan plan)
    {
        switch (plan.Kind)
        {
            case CellPlanKind.Number:
                return new Cell
                {
                    CellReference = reference,
                    DataType = CellValues.Number,
                    CellValue = new CellValue(plan.Content),
                };

            case CellPlanKind.Formula:
                return new Cell
                {
                    CellReference = reference,
                    CellFormula = new CellFormula(plan.Content),
                    CellValue = new CellValue(plan.CachedValue ?? "0"),
                };

            default:
                return new Cell
                {
                    CellReference = reference,
                    DataType = CellValues.InlineString,
                    InlineString = new InlineString(new Text(plan.Content)),
                };
        }
    }
}

/// <summary>Hoja del libro de prueba: sus filas por número real de fila y sus combinaciones.</summary>
internal sealed record SheetPlan(string Name, IReadOnlyList<RowPlan> Rows, IReadOnlyList<string> Merges)
{
    internal static SheetPlan With(string name, params RowPlan[] rows) => new(name, rows, []);

    internal SheetPlan Merged(params string[] merges) => new(Name, Rows, merges);
}

/// <summary>Fila del libro de prueba, con el número de fila que tendrá en el archivo.</summary>
internal sealed record RowPlan(uint Index, IReadOnlyList<CellPlan> Cells)
{
    internal static RowPlan At(uint index, params CellPlan[] cells) => new(index, cells);
}

internal enum CellPlanKind
{
    Text,
    Number,
    Formula,
}

/// <summary>Celda del libro de prueba: texto, número o fórmula con su resultado en caché.</summary>
internal sealed record CellPlan(string Column, string Content, CellPlanKind Kind, string? CachedValue = null)
{
    internal static CellPlan Text(string column, string text) => new(column, text, CellPlanKind.Text);

    internal static CellPlan Number(string column, string value) => new(column, value, CellPlanKind.Number);

    internal static CellPlan Formula(string column, string formula, string cached) =>
        new(column, formula, CellPlanKind.Formula, cached);
}

/// <summary>
/// Lectura estructural de un libro para las pruebas: celdas guardadas, combinaciones, hojas y huella del
/// archivo. Es independiente del lector del producto para que una prueba no se valide con el mismo código
/// que está probando.
/// </summary>
internal static class WorkbookSnapshot
{
    internal static string Sha256(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    internal static IReadOnlyList<string> SheetNames(string path)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);
        WorkbookPart workbookPart = document.WorkbookPart!;

        return [.. workbookPart.Workbook.Sheets!.Elements<Sheet>().Select(sheet => sheet.Name!.Value!)];
    }

    /// <summary>
    /// Todas las celdas de la hoja como referencia → contenido guardado (tipo, valor y fórmula). Es lo que
    /// permite afirmar que una celda fuera del plan no cambió.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> Cells(string path, string sheetName)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);
        Worksheet worksheet = WorksheetOf(document, sheetName);
        Dictionary<string, string> cells = new(StringComparer.Ordinal);

        foreach (Cell cell in worksheet.Descendants<Cell>())
        {
            cells[cell.CellReference!.Value!] = Describe(cell);
        }

        return cells;
    }

    internal static IReadOnlyList<string> Merges(string path, string sheetName)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);
        MergeCells? merges = WorksheetOf(document, sheetName).GetFirstChild<MergeCells>();

        return merges is null
            ? []
            : [.. merges.Elements<MergeCell>().Select(merge => merge.Reference!.Value!)];
    }

    /// <summary>Hijos de primer nivel de la hoja, en el orden en que quedaron escritos en el archivo.</summary>
    internal static IReadOnlyList<string> ChildNames(string path, string sheetName)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);

        return [.. WorksheetOf(document, sheetName).ChildElements.Select(child => child.LocalName)];
    }

    /// <summary>Valor del atributo <c>count</c> de <c>mergeCells</c>, o <c>null</c> cuando el elemento no lo lleva.</summary>
    internal static string? MergeCellsCount(string path, string sheetName)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);

        return WorksheetOf(document, sheetName).GetFirstChild<MergeCells>()?.Count?.InnerText;
    }

    /// <summary>Fórmula y resultado en caché de una celda, leídos del archivo.</summary>
    internal static (string Formula, string Cached) Formula(string path, string sheetName, string reference)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);
        Cell cell = WorksheetOf(document, sheetName)
            .Descendants<Cell>()
            .First(candidate => string.Equals(candidate.CellReference?.Value, reference, StringComparison.Ordinal));

        return (cell.CellFormula?.Text ?? string.Empty, cell.CellValue?.Text ?? string.Empty);
    }

    private static Worksheet WorksheetOf(SpreadsheetDocument document, string sheetName)
    {
        WorkbookPart workbookPart = document.WorkbookPart!;
        Sheet sheet = workbookPart.Workbook.Sheets!.Elements<Sheet>()
            .First(candidate => string.Equals(candidate.Name?.Value, sheetName, StringComparison.OrdinalIgnoreCase));

        return ((WorksheetPart)workbookPart.GetPartById(sheet.Id!.Value!)).Worksheet;
    }

    private static string Describe(Cell cell)
    {
        string type = cell.DataType?.Value.ToString() ?? "number";
        string value = cell.InlineString?.InnerText ?? cell.CellValue?.Text ?? string.Empty;
        string formula = cell.CellFormula?.Text ?? string.Empty;

        return formula.Length == 0 ? $"{type}|{value}" : $"{type}|{value}|={formula}";
    }
}
