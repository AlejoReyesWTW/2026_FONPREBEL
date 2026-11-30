using System.Globalization;
using System.IO;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Escritura quirúrgica del plan sobre un libro abierto con OpenXml (Anexo H.6).
///
/// No reconstruye el libro: modifica solo las celdas del plan y los registros de combinación que falten, y
/// deja el resto del paquete intacto. La prueba de fidelidad del Anexo H.2 mostró que reconstruirlo pierde
/// reglas de formato condicional, los resultados en caché de las fórmulas y precisión.
///
/// El estilo de cada celda (<c>s</c>) no se toca: el valor cambia, el formato no. Trabaja sobre el archivo
/// temporal que le indica el escritor, nunca sobre el original.
/// </summary>
internal static class OpenXmlWorkbookSheetEditor
{
    /// <summary>Encabezado de la columna de la cuota: la fórmula del total se arma con esta columna (Anexo C.7).</summary>
    internal const string CuotaHeader = "CUOTA MENSUAL";

    /// <summary>Aplica el plan sobre el archivo indicado y devuelve el detalle de lo que hizo.</summary>
    /// <param name="path">Libro a modificar: el temporal, nunca el original.</param>
    /// <param name="fileName">Nombre que se muestra en los mensajes, que es el del archivo del analista.</param>
    internal static WorkbookWriteResult ApplyTo(
        string path,
        string fileName,
        WorkbookSheet target,
        PlanillaFillPlan plan)
    {
        string cuotaColumn = target.ColumnOf(CuotaHeader);

        using SpreadsheetDocument document = OpenForWriting(path, fileName);
        WorkbookPart workbookPart = document.WorkbookPart
            ?? throw new WorkbookWriteException($"El archivo {fileName} no tiene la parte del libro.");

        SharedStringTable? sharedStrings = workbookPart.SharedStringTablePart?.SharedStringTable;
        Sheet sheet = FindSheet(workbookPart, target.SheetName, fileName);
        WorksheetPart worksheetPart = (WorksheetPart)workbookPart.GetPartById(sheet.Id!.Value!);
        Worksheet worksheet = worksheetPart.Worksheet;
        SheetData sheetData = worksheet.GetFirstChild<SheetData>()
            ?? throw new WorkbookWriteException($"La hoja \"{target.SheetName}\" no tiene datos.");

        Dictionary<string, Cell> cells = IndexCells(sheetData);
        int applied = 0;

        foreach (PlanillaFillValue value in plan.Values)
        {
            string column = target.ColumnOf(value.Header);
            string reference = column + value.RowNumber.ToString(CultureInfo.InvariantCulture);
            Cell cell = EnsureCell(sheetData, cells, reference);
            RefuseTextFormula(cell, sharedStrings, reference, target.SheetName);

            cell.CellFormula = null;
            cell.DataType = CellValues.Number;
            cell.CellValue = new CellValue(value.Value);
            cell.InlineString = null;
            applied++;
        }

        foreach (PlanillaFillValue total in plan.Totals)
        {
            string column = target.ColumnOf(total.Header);
            string reference = column + total.RowNumber.ToString(CultureInfo.InvariantCulture);
            (int first, int last) = RangeOf(total, plan);
            Cell cell = EnsureCell(sheetData, cells, reference);
            RefuseTextFormula(cell, sharedStrings, reference, target.SheetName);

            cell.DataType = null;
            cell.InlineString = null;
            cell.CellFormula = new CellFormula(FormulaFor(cuotaColumn, first, last));
            cell.CellValue = new CellValue(total.Value);
        }

        int merged = 0;
        List<string> skipped = [];

        foreach (PlanillaFillMerge merge in plan.Merges)
        {
            if (!TryMerge(worksheet, target.ColumnOf(merge.Header), merge, skipped))
            {
                continue;
            }

            merged++;
        }

        worksheet.Save();

        return new WorkbookWriteResult(applied, plan.Totals.Count, merged, skipped);
    }

    /// <summary>
    /// La fórmula del total: la suma del rango cuando el grupo tiene varias filas, o la cuota de la propia
    /// fila cuando tiene una sola (Anexo C.7).
    /// </summary>
    internal static string FormulaFor(string column, int firstRow, int lastRow)
    {
        if (firstRow == lastRow)
        {
            return column + firstRow.ToString(CultureInfo.InvariantCulture);
        }

        StringBuilder formula = new("(");

        for (int row = firstRow; row <= lastRow; row++)
        {
            if (row > firstRow)
            {
                formula.Append('+');
            }

            formula.Append(column).Append(row.ToString(CultureInfo.InvariantCulture));
        }

        return formula.Append(')').ToString();
    }

    /// <summary>Filas que abarca la celda del total: el rango de su grupo, o su propia fila si no combina.</summary>
    internal static (int First, int Last) RangeOf(PlanillaFillValue total, PlanillaFillPlan plan)
    {
        PlanillaFillMerge? merge = plan.Merges.FirstOrDefault(
            candidate => candidate.FirstRow == total.RowNumber &&
                         string.Equals(candidate.Header, total.Header, StringComparison.Ordinal));

        return merge is null ? (total.RowNumber, total.RowNumber) : (merge.FirstRow, merge.LastRow);
    }

    /// <summary>
    /// Combina el rango solo si no existe ya y no se superpone con otra combinación. Nunca descombina:
    /// si la celda ya está combinada de otra forma, se informa y no se toca (Anexo C.5).
    /// </summary>
    private static bool TryMerge(
        Worksheet worksheet,
        string column,
        PlanillaFillMerge merge,
        List<string> skipped)
    {
        if (column.Length == 0 || merge.FirstRow >= merge.LastRow)
        {
            return false;
        }

        string reference = string.Concat(
            column,
            merge.FirstRow.ToString(CultureInfo.InvariantCulture),
            ":",
            column,
            merge.LastRow.ToString(CultureInfo.InvariantCulture));

        MergeCells? mergeCells = worksheet.GetFirstChild<MergeCells>();

        if (mergeCells is not null)
        {
            foreach (MergeCell existing in mergeCells.Elements<MergeCell>())
            {
                string current = existing.Reference?.Value ?? string.Empty;

                if (string.Equals(current, reference, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (Overlaps(current, merge.FirstRow, merge.LastRow))
                {
                    skipped.Add($"{reference}: ya se superpone con la combinación existente {current}.");
                    return false;
                }
            }
        }
        else
        {
            mergeCells = new MergeCells();
            InsertInSchemaOrder(worksheet, mergeCells);
        }

        mergeCells.Append(new MergeCell { Reference = reference });
        return true;
    }

    private static bool Overlaps(string reference, int firstRow, int lastRow)
    {
        string[] parts = reference.Split(':');

        if (parts.Length != 2)
        {
            return false;
        }

        int start = RowOf(parts[0]);
        int end = RowOf(parts[1]);
        string startColumn = ColumnOf(parts[0]);
        string endColumn = ColumnOf(parts[1]);

        return startColumn == endColumn && firstRow <= end && lastRow >= start;
    }

    private static int RowOf(string reference)
    {
        string digits = new([.. reference.Where(char.IsAsciiDigit)]);
        return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out int row) ? row : 0;
    }

    private static string ColumnOf(string reference)
    {
        string letters = new([.. reference.TakeWhile(char.IsLetter)]);
        return letters.ToUpperInvariant();
    }

    /// <summary>Inserta un elemento respetando el orden que exige el esquema de la hoja.</summary>
    private static void InsertInSchemaOrder(Worksheet worksheet, MergeCells mergeCells)
    {
        OpenXmlElement? following = worksheet.Elements<ConditionalFormatting>().FirstOrDefault();
        following ??= worksheet.Elements<DataValidations>().FirstOrDefault();
        following ??= worksheet.Elements<Hyperlinks>().FirstOrDefault();
        following ??= worksheet.Elements<PrintOptions>().FirstOrDefault();
        following ??= worksheet.Elements<PageMargins>().FirstOrDefault();
        following ??= worksheet.Elements<PageSetup>().FirstOrDefault();
        following ??= worksheet.Elements<HeaderFooter>().FirstOrDefault();

        if (following is null)
        {
            worksheet.Append(mergeCells);
            return;
        }

        worksheet.InsertBefore(mergeCells, following);
    }

    private static Dictionary<string, Cell> IndexCells(SheetData sheetData)
    {
        Dictionary<string, Cell> cells = new(StringComparer.OrdinalIgnoreCase);

        foreach (Cell cell in sheetData.Descendants<Cell>())
        {
            string reference = cell.CellReference?.Value ?? string.Empty;

            if (reference.Length > 0 && !cells.ContainsKey(reference))
            {
                cells[reference] = cell;
            }
        }

        return cells;
    }

    /// <summary>
    /// Devuelve la celda, creándola si no existe. Al crearla respeta el orden de columnas y de filas del
    /// esquema, que Excel exige y no tolera.
    /// </summary>
    private static Cell EnsureCell(SheetData sheetData, Dictionary<string, Cell> cells, string reference)
    {
        if (cells.TryGetValue(reference, out Cell? existing))
        {
            return existing;
        }

        int rowNumber = RowOf(reference);
        string column = ColumnOf(reference);
        Row row = EnsureRow(sheetData, rowNumber);
        Cell cell = new() { CellReference = reference };

        Cell? followingRow = row.Elements<Cell>()
            .FirstOrDefault(candidate => ColumnIndex(ColumnOf(candidate.CellReference?.Value ?? "A")) > ColumnIndex(column));

        if (followingRow is null)
        {
            row.Append(cell);
        }
        else
        {
            row.InsertBefore(cell, followingRow);
        }

        cells[reference] = cell;
        return cell;
    }

    private static Row EnsureRow(SheetData sheetData, int rowNumber)
    {
        Row? existing = sheetData.Elements<Row>()
            .FirstOrDefault(candidate => candidate.RowIndex?.Value == (uint)rowNumber);

        if (existing is not null)
        {
            return existing;
        }

        Row row = new() { RowIndex = (uint)rowNumber };
        Row? following = sheetData.Elements<Row>()
            .FirstOrDefault(candidate => (candidate.RowIndex?.Value ?? 0) > (uint)rowNumber);

        if (following is null)
        {
            sheetData.Append(row);
        }
        else
        {
            sheetData.InsertBefore(row, following);
        }

        return row;
    }

    private static int ColumnIndex(string column)
    {
        int index = 0;

        foreach (char character in column)
        {
            index = (index * 26) + (character - 'A' + 1);
        }

        return index;
    }

    private static Sheet FindSheet(WorkbookPart workbookPart, string sheetName, string fileName)
    {
        Sheet? sheet = workbookPart.Workbook.Sheets?.Elements<Sheet>()
            .FirstOrDefault(candidate => string.Equals(candidate.Name?.Value, sheetName, StringComparison.OrdinalIgnoreCase));

        if (sheet?.Id?.Value is null)
        {
            throw new WorkbookWriteException($"La hoja \"{sheetName}\" no existe en {fileName}.");
        }

        return sheet;
    }

    private static SpreadsheetDocument OpenForWriting(string path, string fileName)
    {
        if (!File.Exists(path))
        {
            throw new WorkbookWriteException($"El archivo {fileName} no existe.");
        }

        try
        {
            return SpreadsheetDocument.Open(path, true);
        }
        catch (IOException exception)
        {
            throw new WorkbookWriteException(
                $"{fileName} está abierto en otro programa. Hay que cerrarlo y volver a intentar.",
                exception);
        }
        catch (Exception exception) when (exception is OpenXmlPackageException or InvalidDataException)
        {
            throw new WorkbookWriteException($"{fileName} no es un libro de Excel válido o está dañado.", exception);
        }
    }

    /// <summary>
    /// Indica si la celda guarda una fórmula como texto —<c>'=27711*2'</c>— y no un número. No se evalúa ni se
    /// pisa: hay que convertirla antes de continuar.
    /// </summary>
    internal static bool HoldsTextFormula(Cell cell, SharedStringTable? sharedStrings) =>
        AmountText.IsTextFormula(TextOf(cell, sharedStrings));

    /// <summary>
    /// Nunca se escribe sobre una celda que guarda una fórmula como texto: reemplazarla borraría lo que el
    /// analista tiene que convertir. La escritura se detiene con el motivo y el original no se toca.
    /// </summary>
    private static void RefuseTextFormula(Cell cell, SharedStringTable? sharedStrings, string reference, string sheetName)
    {
        if (HoldsTextFormula(cell, sharedStrings))
        {
            throw new WorkbookWriteException(
                $"La celda {reference} de la hoja \"{sheetName}\" tiene una fórmula guardada como texto; " +
                "hay que convertirla en número antes de continuar.");
        }
    }

    private static string TextOf(Cell cell, SharedStringTable? sharedStrings)
    {
        if (cell.DataType?.Value == CellValues.SharedString &&
            int.TryParse(
                cell.CellValue?.Text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int index) &&
            sharedStrings is not null &&
            index >= 0 &&
            index < sharedStrings.ChildElements.Count)
        {
            return sharedStrings.ChildElements[index].InnerText;
        }

        return cell.InlineString?.InnerText ?? cell.CellValue?.Text ?? string.Empty;
    }
}
