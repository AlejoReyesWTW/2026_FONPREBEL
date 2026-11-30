using System.Globalization;
using System.IO;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Foto estructural de un libro para comparar dos versiones del mismo archivo (A31): qué hojas tiene, qué
/// celdas guarda cada hoja con su tipo, su valor y su fórmula, y qué combinaciones declara.
/// </summary>
/// <remarks>
/// Compara datos de celda y combinaciones, no el XML ni las marcas de tiempo del paquete: así una
/// reserialización del archivo no se informa como un cambio de datos, y un cambio de datos no se puede tapar
/// con una diferencia de formato.
/// </remarks>
internal sealed class WorkbookPartsMap
{
    private readonly Dictionary<string, SheetParts> _sheets;

    private WorkbookPartsMap(Dictionary<string, SheetParts> sheets, IReadOnlyList<string> names)
    {
        _sheets = sheets;
        SheetNames = names;
    }

    /// <summary>Hojas del libro, en el orden del archivo.</summary>
    internal IReadOnlyList<string> SheetNames { get; }

    /// <summary>Lee el libro completo. No lo modifica.</summary>
    internal static WorkbookPartsMap Open(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using SpreadsheetDocument document = SpreadsheetDocument.Open(stream, false);

        WorkbookPart workbookPart = document.WorkbookPart
            ?? throw new WorkbookWriteException($"{Path.GetFileName(path)} no es un libro de Excel válido: no tiene partes.");

        SharedStringTable? sharedStrings = workbookPart.SharedStringTablePart?.SharedStringTable;
        Dictionary<string, SheetParts> sheets = new(StringComparer.OrdinalIgnoreCase);
        List<string> names = [];

        foreach (Sheet sheet in workbookPart.Workbook.Sheets?.Elements<Sheet>() ?? [])
        {
            string name = sheet.Name?.Value ?? string.Empty;

            if (name.Length == 0 || sheet.Id?.Value is null)
            {
                continue;
            }

            WorksheetPart worksheetPart = (WorksheetPart)workbookPart.GetPartById(sheet.Id.Value);
            sheets[name] = SheetParts.Of(worksheetPart.Worksheet, sharedStrings);
            names.Add(name);
        }

        return new WorkbookPartsMap(sheets, names);
    }

    /// <summary>La hoja pedida, o <c>null</c> si el libro no la tiene.</summary>
    internal SheetParts? Sheet(string name) => _sheets.TryGetValue(name, out SheetParts? sheet) ? sheet : null;
}

/// <summary>Celdas y combinaciones de una hoja, con el contenido tal como está guardado.</summary>
internal sealed class SheetParts
{
    private SheetParts(IReadOnlyDictionary<string, string> cells, IReadOnlyList<string> merges)
    {
        Cells = cells;
        Merges = merges;
    }

    /// <summary>Referencia de celda («H5») → tipo, valor guardado y fórmula.</summary>
    internal IReadOnlyDictionary<string, string> Cells { get; }

    /// <summary>Rangos combinados declarados, en el orden del archivo.</summary>
    internal IReadOnlyList<string> Merges { get; }

    internal static SheetParts Of(Worksheet worksheet, SharedStringTable? sharedStrings)
    {
        Dictionary<string, string> cells = new(StringComparer.Ordinal);

        foreach (Cell cell in worksheet.Descendants<Cell>())
        {
            string reference = cell.CellReference?.Value ?? string.Empty;

            if (reference.Length > 0)
            {
                cells[reference] = Describe(cell, sharedStrings);
            }
        }

        MergeCells? merges = worksheet.GetFirstChild<MergeCells>();

        return new SheetParts(
            cells,
            merges is null ? [] : [.. merges.Elements<MergeCell>().Select(merge => merge.Reference?.Value ?? string.Empty)]);
    }

    /// <summary>
    /// Texto de la celda con su tipo y su fórmula. El valor de una celda de texto se resuelve desde la tabla
    /// de cadenas compartidas para comparar el texto y no su índice, que puede cambiar sin que cambie el libro.
    /// </summary>
    private static string Describe(Cell cell, SharedStringTable? sharedStrings)
    {
        string type = cell.DataType?.Value.ToString() ?? "number";
        string value = cell.InlineString?.InnerText ?? SharedText(cell, sharedStrings);
        string formula = cell.CellFormula?.Text ?? string.Empty;

        return formula.Length == 0 ? $"{type}|{value}" : $"{type}|{value}|{formula}";
    }

    private static string SharedText(Cell cell, SharedStringTable? sharedStrings)
    {
        string raw = cell.CellValue?.Text ?? string.Empty;

        if (cell.DataType?.Value != CellValues.SharedString || sharedStrings is null)
        {
            return raw;
        }

        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) &&
               index >= 0 &&
               index < sharedStrings.ChildElements.Count
            ? sharedStrings.ChildElements[index].InnerText
            : raw;
    }
}
