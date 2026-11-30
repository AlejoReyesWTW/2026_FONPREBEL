using System.Globalization;
using System.IO;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Lector de libros de Excel con OpenXml SDK (apartado 2.1 y Anexo H.4).
///
/// Lee el valor <b>guardado</b> en la celda, no el que muestra el formato: una celda con formato
/// "#.##0" muestra 1.476.795 y guarda 1476794,55, y la precisión exacta es un requisito (Anexo C.5).
/// Para las celdas con fórmula lee el resultado en caché, que es lo que el archivo tiene guardado.
///
/// No convierte números a <c>double</c>: devuelve el texto tal cual, de modo que la escritura posterior
/// pueda reproducirlo sin pérdida.
/// </summary>
public sealed class OpenXmlWorkbookReader : IWorkbookReader
{
    /// <inheritdoc />
    public IReadOnlyList<string> ListSheets(string path)
    {
        using OpenWorkbook workbook = Open(path);
        WorkbookPart workbookPart = workbook.Document.WorkbookPart
            ?? throw new WorkbookReadException($"El archivo {path} no tiene la parte del libro: no es un libro de Excel válido.");

        List<string> names = [];

        foreach (Sheet sheet in worksheetOrEmpty(workbookPart))
        {
            string name = sheet.Name?.Value ?? string.Empty;
            if (name.Length > 0)
            {
                names.Add(name);
            }
        }

        return names;
    }

    /// <inheritdoc />
    public WorkbookSheet ReadSheet(string path, string sheetName)
    {
        if (string.IsNullOrWhiteSpace(sheetName))
        {
            throw new WorkbookReadException("No se indicó la hoja que se quiere leer.");
        }

        using OpenWorkbook workbook = Open(path);
        WorkbookPart workbookPart = workbook.Document.WorkbookPart
            ?? throw new WorkbookReadException($"El archivo {path} no tiene la parte del libro: no es un libro de Excel válido.");

        Sheet? sheet = worksheetOrEmpty(workbookPart)
            .FirstOrDefault(candidate => string.Equals(
                candidate.Name?.Value,
                sheetName,
                StringComparison.OrdinalIgnoreCase));

        if (sheet is null)
        {
            string available = string.Join(", ", ListSheets(path));
            throw new WorkbookReadException(
                $"La hoja \"{sheetName}\" no existe en {Path.GetFileName(path)}. Las hojas del archivo son: {available}.");
        }

        if (sheet.Id?.Value is null)
        {
            throw new WorkbookReadException($"La hoja \"{sheetName}\" no tiene identificador: el archivo está dañado.");
        }

        WorksheetPart worksheetPart = (WorksheetPart)workbookPart.GetPartById(sheet.Id.Value);
        SharedStringTable? sharedStrings = workbookPart.SharedStringTablePart?.SharedStringTable;

        List<Row> rows = [.. worksheetPart.Worksheet.Descendants<Row>()];

        int headerIndex = rows.FindIndex(row => CellsOf(row).Any(cell => !string.IsNullOrWhiteSpace(ReadCell(cell, sharedStrings))));

        if (headerIndex < 0)
        {
            return new WorkbookSheet(sheetName, [], []);
        }

        Row headerRow = rows[headerIndex];
        Dictionary<string, string> headersByColumn = [];

        foreach (Cell cell in CellsOf(headerRow))
        {
            string text = ReadCell(cell, sharedStrings).Trim();
            string column = ColumnOf(cell);

            if (column.Length > 0 && text.Length > 0 && !headersByColumn.ContainsKey(column))
            {
                headersByColumn[column] = text;
            }
        }

        List<string> headers = [.. headersByColumn.Values];
        List<WorkbookRow> dataRows = [];

        foreach (Row row in rows.Skip(headerIndex + 1))
        {
            Dictionary<string, string> values = new(StringComparer.Ordinal);
            bool anyValue = false;

            foreach (Cell cell in CellsOf(row))
            {
                string column = ColumnOf(cell);
                if (!headersByColumn.TryGetValue(column, out string? header))
                {
                    continue;
                }

                string text = ReadCell(cell, sharedStrings);
                if (text.Length == 0)
                {
                    continue;
                }

                values[header] = text;
                anyValue = true;
            }

            if (anyValue)
            {
                dataRows.Add(new WorkbookRow((int)(row.RowIndex?.Value ?? 0), values));
            }
        }

        Dictionary<string, string> columnByHeader = new(StringComparer.Ordinal);

        foreach ((string column, string header) in headersByColumn)
        {
            columnByHeader[FonPrebel.Application.Validation.ExcelColumnMap.Normalize(header)] = column;
        }

        return new WorkbookSheet(sheetName, headers, dataRows, columnByHeader);
    }

    private static IEnumerable<Sheet> worksheetOrEmpty(WorkbookPart workbookPart)
    {
        Sheets? sheets = workbookPart.Workbook.Sheets;
        return sheets is null ? [] : sheets.Elements<Sheet>();
    }

    private static IEnumerable<Cell> CellsOf(Row row) => row.Elements<Cell>();

    private static string ColumnOf(Cell cell)
    {
        string reference = cell.CellReference?.Value ?? string.Empty;
        int length = 0;

        while (length < reference.Length && char.IsLetter(reference[length]))
        {
            length++;
        }

        return reference[..length].ToUpperInvariant();
    }

    private static string ReadCell(Cell cell, SharedStringTable? sharedStrings)
    {
        if (cell.CellFormula is not null && cell.CellValue is null)
        {
            return string.Empty;
        }

        string raw = cell.CellValue?.Text ?? string.Empty;

        if (raw.Length == 0 && cell.InlineString is not null)
        {
            return cell.InlineString.InnerText;
        }

        CellValues? type = cell.DataType?.Value;

        if (type == CellValues.SharedString)
        {
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
            {
                return string.Empty;
            }

            if (sharedStrings is null || index < 0 || index >= sharedStrings.ChildElements.Count)
            {
                return string.Empty;
            }

            return sharedStrings.ChildElements[index].InnerText;
        }

        if (type == CellValues.InlineString)
        {
            return cell.InlineString?.InnerText ?? raw;
        }

        return raw;
    }

    /// <summary>
    /// Abre el libro para lectura sobre un flujo propio con <see cref="FileShare.ReadWrite"/>.
    /// </summary>
    /// <remarks>
    /// A61: el mismo aplicativo comprueba la escritura de la PLANILLA mientras este lector tiene la BASE o la
    /// PLANILLA abierta. Con la apertura por ruta, la biblioteca de paquetes tomaba el archivo negando la
    /// escritura, así que la comprobación del propio aplicativo fallaba con «ciérrala si está abierta en Excel»
    /// sin que hubiera nada abierto en Excel. El flujo propio deja convivir la comprobación, otra lectura y la
    /// escritura del mismo aplicativo, y un programa que sí tenga el libro abierto en exclusiva sigue bloqueando
    /// la lectura y se informa con ese motivo.
    /// </remarks>
    private static OpenWorkbook Open(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new WorkbookReadException("No se indicó la ruta del libro que se quiere leer.");
        }

        if (!File.Exists(path))
        {
            throw new WorkbookReadException($"El archivo {path} no existe.");
        }

        string fileName = Path.GetFileName(path);
        FileStream? stream = null;

        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            return new OpenWorkbook(SpreadsheetDocument.Open(stream, false), stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            stream?.Dispose();

            throw new WorkbookReadException(
                $"No se pudo abrir {fileName}: puede estar en uso por otro programa.",
                exception);
        }
        catch (Exception exception) when (exception is OpenXmlPackageException or FileFormatException or InvalidDataException)
        {
            stream?.Dispose();

            throw new WorkbookReadException($"{fileName} no es un libro de Excel válido o está dañado.", exception);
        }
    }

    /// <summary>El libro abierto y el flujo propio que lo mantiene abierto; se cierran los dos.</summary>
    private sealed class OpenWorkbook : IDisposable
    {
        public OpenWorkbook(SpreadsheetDocument document, FileStream stream)
        {
            Document = document;
            Stream = stream;
        }

        public SpreadsheetDocument Document { get; }

        public FileStream Stream { get; }

        public void Dispose()
        {
            Document.Dispose();
            Stream.Dispose();
        }
    }
}
