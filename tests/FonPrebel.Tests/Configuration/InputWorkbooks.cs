using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// S154: libros reales con los ENCABEZADOS propios de cada insumo, para que la comprobación por contenido tenga
/// algo que distinguir. El ayudante de los ensayos de Excel escribe el mismo encabezado en todas las hojas de
/// todos los libros —BASE y PLANILLA—, así que no sirve para distinguir un libro de otro.
/// </summary>
internal static class InputWorkbooks
{
    /// <summary>Encabezados de la hoja de la BASE (Anexo A): la cuota es la columna que trae los importes.</summary>
    internal static readonly string[] BaseHeaders =
    [
        "RAMO", "CEDULA ASOCIADO", "NOMBRE ASOCIADO", "RIESGO ASEGURADO", "COMPAÑÍA",
        "CONCEPTO", "# PÓLIZA", "CUOTA MENSUAL", "TOTAL MENSUAL POLIZA",
    ];

    /// <summary>Encabezados de la hoja de la PLANILLA (Anexo B): trae MES, CELULAR y CORREO ELECTRONICO.</summary>
    internal static readonly string[] PlanillaHeaders =
    [
        "MES", "CEDULA ASOCIADO", "NOMBRE ASOCIADO", "RIESGO ASEGURADO", "COMPAÑÍA",
        "CONCEPTO", "# PÓLIZA", "CUOTA MENSUAL", "TOTAL MENSUAL POLIZA", "CELULAR", "CORREO ELECTRONICO",
    ];

    internal const string Cedula = "900000001";
    internal const string Poliza = "81000602371";
    internal const string Celular = "3000000000";
    internal const string Correo = "jubilado@ejemplo.test";
    internal const string Cuota = "48699.2";

    /// <summary>El Excel anual de la BASE: cada hoja nombrada trae sus pólizas con importe en CUOTA MENSUAL.</summary>
    internal static string Base(string path, params string[] sheetNames) =>
        Create(path, BaseHeaders, withAmounts: true, mes: false, sheetNames);

    /// <summary>El Excel anual con las columnas de la BASE pero sin ningún importe en CUOTA MENSUAL.</summary>
    internal static string BaseWithoutAmounts(string path, params string[] sheetNames) =>
        Create(path, BaseHeaders, withAmounts: false, mes: false, sheetNames);

    /// <summary>La PLANILLA que el analista rellena a mano y que llega vacía en CUOTA MENSUAL.</summary>
    internal static string Planilla(string path, params string[] sheetNames) =>
        Create(path, PlanillaHeaders, withAmounts: false, mes: true, sheetNames);

    private static string Create(string path, string[] headers, bool withAmounts, bool mes, string[] sheetNames)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        WorkbookPart workbookPart = document.AddWorkbookPart();
        workbookPart.Workbook = new Workbook();
        Sheets sheets = workbookPart.Workbook.AppendChild(new Sheets());
        uint sheetId = 1;

        foreach (string name in sheetNames)
        {
            WorksheetPart part = workbookPart.AddNewPart<WorksheetPart>();
            SheetData data = new();

            data.Append(RowOf(
                1,
                headers.Select((header, index) => TextCell(Column(index + 1) + "1", header))));
            data.Append(RowOf(2, DataCells(withAmounts, mes, name)));

            part.Worksheet = new Worksheet(data);
            sheets.Append(new Sheet { Id = workbookPart.GetIdOfPart(part), SheetId = sheetId++, Name = name });
        }

        workbookPart.Workbook.Save();

        return path;
    }

    private static IEnumerable<Cell> DataCells(bool withAmounts, bool mes, string sheetName)
    {
        List<Cell> cells = [];

        if (mes)
        {
            cells.Add(TextCell("A2", sheetName));
        }

        cells.Add(TextCell("B2", Cedula));
        cells.Add(TextCell("C2", "JUBILADO"));
        cells.Add(TextCell("G2", Poliza));

        if (withAmounts)
        {
            cells.Add(new Cell
            {
                CellReference = "H2",
                DataType = CellValues.Number,
                CellValue = new CellValue(Cuota),
            });
        }

        if (mes)
        {
            cells.Add(TextCell("J2", Celular));
            cells.Add(TextCell("K2", Correo));
        }

        return cells;
    }

    private static Row RowOf(uint rowIndex, IEnumerable<Cell> cells)
    {
        Row row = new() { RowIndex = rowIndex };

        foreach (Cell cell in cells)
        {
            row.Append(cell);
        }

        return row;
    }

    private static Cell TextCell(string reference, string text) => new()
    {
        CellReference = reference,
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(text)),
    };

    private static string Column(int number)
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
}
