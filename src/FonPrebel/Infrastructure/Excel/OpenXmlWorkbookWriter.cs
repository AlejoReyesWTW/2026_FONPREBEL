using System.Globalization;
using System.IO;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Escritor quirúrgico con OpenXml SDK (Anexo H.6).
///
/// No reconstruye el libro: modifica solo las celdas del plan y los registros de combinación que falten,
/// y deja el resto del paquete intacto. La prueba de fidelidad del Anexo H.2 mostró que reconstruirlo
/// pierde reglas de formato condicional, los resultados en caché de las fórmulas y precisión.
///
/// El estilo de cada celda (<c>s</c>) no se toca: el valor cambia, el formato no.
/// </summary>
public sealed class OpenXmlWorkbookWriter : IWorkbookWriter
{
    private const string CuotaHeader = "CUOTA MENSUAL";

    /// <inheritdoc />
    public WorkbookWriteResult Apply(string path, WorkbookSheet target, PlanillaFillPlan plan)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.IsBlocked)
        {
            throw new WorkbookWriteException(
                "El plan tiene conflictos o columnas faltantes: no se escribe nada. " + string.Join(" ", plan.BlockingIssues));
        }

        if (plan.Conflicts.Count > 0)
        {
            throw new WorkbookWriteException(
                $"El plan tiene {plan.Conflicts.Count} conflicto(s): no se escribe nada hasta resolverlos.");
        }

        string cuotaColumn = target.ColumnOf(CuotaHeader);

        if (plan.Totals.Count > 0 && cuotaColumn.Length == 0)
        {
            throw new WorkbookWriteException($"La hoja \"{target.SheetName}\" no tiene la columna {CuotaHeader}.");
        }

        using SpreadsheetDocument document = OpenForWriting(path);
        WorkbookPart workbookPart = document.WorkbookPart
            ?? throw new WorkbookWriteException($"El archivo {Path.GetFileName(path)} no tiene la parte del libro.");

        Sheet sheet = FindSheet(workbookPart, target.SheetName, path);
        WorksheetPart worksheetPart = (WorksheetPart)workbookPart.GetPartById(sheet.Id!.Value!);
        Worksheet worksheet = worksheetPart.Worksheet;
        SheetData sheetData = worksheet.GetFirstChild<SheetData>()
            ?? throw new WorkbookWriteException($"La hoja \"{target.SheetName}\" no tiene datos.");

        Dictionary<string, Cell> cells = IndexCells(sheetData);
        int applied = 0;

        foreach (PlanillaFillValue value in plan.Values)
        {
            string column = target.ColumnOf(value.Header);

            if (column.Length == 0)
            {
                throw new WorkbookWriteException($"La hoja \"{target.SheetName}\" no tiene la columna {value.Header}.");
            }

            Cell cell = EnsureCell(sheetData, cells, column + value.RowNumber.ToString(CultureInfo.InvariantCulture));
            cell.CellFormula = null;
            cell.DataType = CellValues.Number;
            cell.CellValue = new CellValue(value.Value);
            cell.InlineString = null;
            applied++;
        }

        foreach (PlanillaFillValue total in plan.Totals)
        {
            string column = target.ColumnOf(total.Header);

            if (column.Length == 0)
            {
                throw new WorkbookWriteException($"La hoja \"{target.SheetName}\" no tiene la columna {total.Header}.");
            }

            (int first, int last) = RangeOf(total, plan);
            Cell cell = EnsureCell(sheetData, cells, column + total.RowNumber.ToString(CultureInfo.InvariantCulture));
            cell.DataType = null;
            cell.InlineString = null;
            cell.CellFormula = new CellFormula(BuildFormula(cuotaColumn, first, last));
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
    /// La fórmula del total: la suma del rango cuando el grupo tiene varias filas, o la cuota de la
    /// propia fila cuando tiene una sola (Anexo C.7).
    /// </summary>
    private static string BuildFormula(string column, int firstRow, int lastRow)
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

    private static (int First, int Last) RangeOf(PlanillaFillValue total, PlanillaFillPlan plan)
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

    private static Sheet FindSheet(WorkbookPart workbookPart, string sheetName, string path)
    {
        Sheet? sheet = workbookPart.Workbook.Sheets?.Elements<Sheet>()
            .FirstOrDefault(candidate => string.Equals(candidate.Name?.Value, sheetName, StringComparison.OrdinalIgnoreCase));

        if (sheet?.Id?.Value is null)
        {
            throw new WorkbookWriteException(
                $"La hoja \"{sheetName}\" no existe en {Path.GetFileName(path)}.");
        }

        return sheet;
    }

    private static SpreadsheetDocument OpenForWriting(string path)
    {
        if (!File.Exists(path))
        {
            throw new WorkbookWriteException($"El archivo {path} no existe.");
        }

        try
        {
            return SpreadsheetDocument.Open(path, true);
        }
        catch (IOException exception)
        {
            throw new WorkbookWriteException(
                $"{Path.GetFileName(path)} está abierto en otro programa. Cerralo y volvé a intentar.",
                exception);
        }
        catch (Exception exception) when (exception is OpenXmlPackageException or InvalidDataException)
        {
            throw new WorkbookWriteException(
                $"{Path.GetFileName(path)} no es un libro de Excel válido o está dañado.",
                exception);
        }
    }
}
