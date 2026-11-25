using System.IO;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;
using FonPrebel.Infrastructure.Excel;
using Xunit;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// Fija el requisito del Anexo H.3 y H.4: los valores se leen tal como están guardados —sin redondear
/// y con el resultado en caché de las fórmulas— y las columnas se ubican por nombre de encabezado,
/// nunca por posición.
/// </summary>
public sealed class OpenXmlWorkbookReaderTests : IDisposable
{
    private readonly string _folder;
    private readonly OpenXmlWorkbookReader _reader = new();

    public OpenXmlWorkbookReaderTests()
    {
        _folder = Path.Combine(Path.GetTempPath(), "fonprebel-excel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void Lists_the_sheets_in_file_order()
    {
        string path = SampleWorkbook("orden.xlsx", "AGOSTO", "AGOSTO 2026");

        IReadOnlyList<string> sheets = _reader.ListSheets(path);

        Assert.Equal(["AGOSTO", "AGOSTO 2026"], sheets);
    }

    [Fact]
    public void Reads_the_value_stored_in_the_cell_and_not_the_rounded_one()
    {
        string path = SampleWorkbook("valores.xlsx", "AGOSTO 2026");

        WorkbookSheet sheet = _reader.ReadSheet(path, "AGOSTO 2026");

        Assert.Equal("1476794.55", sheet.Rows[0].Value("CUOTA MENSUAL"));
        Assert.Equal("201761.12833333333", sheet.Rows[1].Value("CUOTA MENSUAL"));
    }

    [Fact]
    public void Reads_the_cached_result_of_a_formula_cell()
    {
        string path = SampleWorkbook("formula.xlsx", "AGOSTO 2026");

        WorkbookSheet sheet = _reader.ReadSheet(path, "AGOSTO 2026");

        Assert.Equal("1476794.55", sheet.Rows[0].Value("TOTAL MENSUAL POLIZA"));
    }

    [Fact]
    public void Keeps_the_header_text_exactly_as_the_file_has_it()
    {
        string path = SampleWorkbook("encabezados.xlsx", "AGOSTO 2026");

        WorkbookSheet sheet = _reader.ReadSheet(path, "AGOSTO 2026");

        Assert.Contains("COMPAÑÍA", sheet.Headers);
        Assert.Contains("# PÓLIZA", sheet.Headers);
    }

    [Fact]
    public void Reports_the_sheet_name_and_the_available_ones_when_the_sheet_does_not_exist()
    {
        string path = SampleWorkbook("falta.xlsx", "AGOSTO", "AGOSTO 2026");

        WorkbookReadException error = Assert.Throws<WorkbookReadException>(
            () => _reader.ReadSheet(path, "DICIEMBRE"));

        Assert.Contains("DICIEMBRE", error.Message, StringComparison.Ordinal);
        Assert.Contains("AGOSTO 2026", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Reports_a_clear_reason_when_the_file_does_not_exist()
    {
        string path = Path.Combine(_folder, "no-existe.xlsx");

        WorkbookReadException error = Assert.Throws<WorkbookReadException>(() => _reader.ListSheets(path));

        Assert.Contains("no existe", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Matches_columns_ignoring_accents_case_and_extra_spaces()
    {
        IReadOnlyList<string> headers = [" Ramo ", "Compañia", "#  POLIZA", "Cuota  Mensual"];

        ExcelColumnResolution resolution = ExcelColumnMap.Resolve(
            headers,
            ["RAMO", "COMPAÑÍA", "# PÓLIZA", "CUOTA MENSUAL"]);

        Assert.True(resolution.IsComplete);
        Assert.Equal("Compañia", resolution.Resolved["COMPAÑÍA"]);
    }

    [Fact]
    public void Reports_the_columns_that_are_missing()
    {
        ExcelColumnResolution resolution = ExcelColumnMap.Resolve(
            ["RAMO", "CEDULA ASOCIADO"],
            ["CEDULA ASOCIADO", "# PÓLIZA", "CUOTA MENSUAL"]);

        Assert.False(resolution.IsComplete);
        Assert.Equal(["# PÓLIZA", "CUOTA MENSUAL"], resolution.Missing);
    }

    private string SampleWorkbook(string fileName, params string[] sheetNames)
    {
        string path = Path.Combine(_folder, fileName);

        using SpreadsheetDocument document = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        WorkbookPart workbookPart = document.AddWorkbookPart();
        workbookPart.Workbook = new Workbook();
        Sheets sheets = workbookPart.Workbook.AppendChild(new Sheets());
        uint sheetId = 1;

        foreach (string sheetName in sheetNames)
        {
            WorksheetPart worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            SheetData data = new();

            if (sheetName == "AGOSTO 2026")
            {
                data.Append(HeaderRow());
                data.Append(DataRow(2, "15376284", "23147", "1476794.55", "1476794.55"));
                data.Append(DataRow(3, "43687090", "23160099", "201761.12833333333", null));
            }
            else
            {
                data.Append(HeaderRow());
            }

            worksheetPart.Worksheet = new Worksheet(data);
            sheets.Append(new Sheet
            {
                Id = workbookPart.GetIdOfPart(worksheetPart),
                SheetId = sheetId++,
                Name = sheetName,
            });
        }

        workbookPart.Workbook.Save();
        return path;
    }

    private static Row HeaderRow()
    {
        Row row = new() { RowIndex = 1 };
        string[] headers =
        [
            "RAMO", "CEDULA ASOCIADO", "NOMBRE ASOCIADO", "RIESGO ASEGURADO", "COMPAÑÍA",
            "CONCEPTO", "# PÓLIZA", "CUOTA MENSUAL", "TOTAL MENSUAL POLIZA",
        ];

        for (int index = 0; index < headers.Length; index++)
        {
            row.Append(TextCell(Column(index) + "1", headers[index]));
        }

        return row;
    }

    private static Row DataRow(uint rowIndex, string cedula, string poliza, string cuota, string? total)
    {
        Row row = new() { RowIndex = rowIndex };
        row.Append(TextCell("B" + rowIndex, cedula));
        row.Append(TextCell("G" + rowIndex, poliza));
        row.Append(NumberCell("H" + rowIndex, cuota));

        if (total is not null)
        {
            Cell totalCell = NumberCell("I" + rowIndex, total);
            totalCell.CellFormula = new CellFormula("H" + rowIndex);
            row.Append(totalCell);
        }

        return row;
    }

    private static Cell TextCell(string reference, string text) => new()
    {
        CellReference = reference,
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(text)),
    };

    private static Cell NumberCell(string reference, string value) => new()
    {
        CellReference = reference,
        DataType = CellValues.Number,
        CellValue = new CellValue(value),
    };

    private static string Column(int zeroBasedIndex)
    {
        int value = zeroBasedIndex + 1;
        string column = string.Empty;

        while (value > 0)
        {
            int remainder = (value - 1) % 26;
            column = (char)('A' + remainder) + column;
            value = (value - 1) / 26;
        }

        return column;
    }
}
