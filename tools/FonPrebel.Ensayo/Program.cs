using System.Globalization;
using System.IO;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Application.Validation;
using FonPrebel.Infrastructure.Excel;

// Ensayo del llenado del Consolidado 2 (Anexo H).
//
//   (sin banderas)   lee los dos libros y muestra qué escribiría. No toca nada.
//   --escribir       copia el Consolidado 2 a un archivo aparte y escribe ahí. El original no se toca.
//   --probar         además vacía las columnas de valores en la copia antes de escribir, para ver el
//                    llenado completo como si la planilla estuviera en blanco.
//
// En ningún caso escribe sobre el archivo original.

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

string[] flags = [.. args.Where(argument => argument.StartsWith("--", StringComparison.Ordinal))];
string[] values = [.. args.Where(argument => !argument.StartsWith("--", StringComparison.Ordinal))];

if (values.Length < 4)
{
    Console.WriteLine("Uso:");
    Console.WriteLine("  FonPrebel.Ensayo \"<Consolidado 1>\" \"<hoja>\" \"<Consolidado 2>\" \"<hoja>\" [--escribir | --probar]");
    Console.WriteLine();
    Console.WriteLine("  sin banderas   lee y muestra qué escribiría, sin modificar nada");
    Console.WriteLine("  --escribir     escribe sobre una copia del Consolidado 2");
    Console.WriteLine("  --probar       vacía los valores en la copia y escribe, para ver el llenado completo");
    return 2;
}

bool write = flags.Contains("--escribir") || flags.Contains("--probar");
bool clear = flags.Contains("--probar");

string sourcePath = values[0];
string sourceSheet = values[1];
string targetPath = values[2];
string targetSheet = values[3];

OpenXmlWorkbookReader reader = new();
OpenXmlWorkbookWriter writer = new();
PlanillaFillCalculator calculator = new();

try
{
    Console.WriteLine(write
        ? "ENSAYO CON ESCRITURA — sobre una copia, nunca sobre el original"
        : "ENSAYO — no se escribe ningún archivo");
    Console.WriteLine(new string('-', 78));

    string workingPath = targetPath;

    if (write)
    {
        workingPath = Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(targetPath)) ?? ".",
            Path.GetFileNameWithoutExtension(targetPath) + ".prueba.xlsx");

        File.Copy(targetPath, workingPath, overwrite: true);
        Console.WriteLine($"Copia de trabajo: {workingPath}");
    }

    WorkbookSheet source = reader.ReadSheet(sourcePath, sourceSheet);
    WorkbookSheet target = reader.ReadSheet(workingPath, targetSheet);

    if (write && clear)
    {
        int cleared = ClearPolicyValues(workingPath, target);
        Console.WriteLine($"Valores vaciados en la copia: {cleared} celdas");
        target = reader.ReadSheet(workingPath, targetSheet);
    }

    Console.WriteLine($"Consolidado 1: \"{source.SheetName}\" — {source.Count} filas, {PolicyRows(source)} de póliza");
    Console.WriteLine($"Consolidado 2: \"{target.SheetName}\" — {target.Count} filas, {PolicyRows(target)} de póliza");
    Console.WriteLine(new string('-', 78));

    PlanillaFillPlan plan = calculator.Build(source, target);

    if (plan.BlockingIssues.Count > 0)
    {
        Console.WriteLine("NO SE PUEDE CONTINUAR:");
        foreach (string issue in plan.BlockingIssues)
        {
            Console.WriteLine("  - " + issue);
        }

        return 1;
    }

    Console.WriteLine("QUÉ SE ESCRIBIRÍA");
    Console.WriteLine($"  cuotas a completar:       {plan.Values.Count}");
    Console.WriteLine($"  totales por grupo:        {plan.Totals.Count}");
    Console.WriteLine($"  celdas a combinar:        {plan.Merges.Count(merge => merge.FirstRow != merge.LastRow)}");
    Console.WriteLine($"  filas sin dato de origen: {plan.Skipped.Count}");
    Console.WriteLine($"  conflictos:               {plan.Conflicts.Count}");
    PrintSample("FILAS SIN DATO (primeras 10)", plan.Skipped.Select(skip => skip.Reason));
    PrintSample("CONFLICTOS (primeros 10)", plan.Conflicts.Select(conflict =>
        $"fila {conflict.RowNumber} [{conflict.Header}]: el archivo dice {conflict.CurrentValue} y el consolidado {conflict.ExpectedValue}"));

    if (write && plan.Conflicts.Count == 0)
    {
        Console.WriteLine(new string('-', 78));
        WorkbookWriteResult result = writer.Apply(workingPath, target, plan);
        Console.WriteLine("ESCRITO: " + result.Summary);

        foreach (string skipped in result.SkippedMerges.Take(5))
        {
            Console.WriteLine("  combinación omitida: " + skipped);
        }

        Console.WriteLine($"Archivo escrito: {workingPath}");
    }
    else if (write)
    {
        Console.WriteLine();
        Console.WriteLine("NO SE ESCRIBIÓ: hay conflictos. Resolvelos o usá --probar sobre una copia vacía.");
    }

    Console.WriteLine(new string('-', 78));
    Console.WriteLine(write ? "FIN — el archivo original no se tocó." : "ENSAYO TERMINADO — no se modificó ningún archivo.");
    return 0;
}
catch (WorkbookReadException error)
{
    Console.WriteLine("ERROR DE LECTURA: " + error.Message);
    return 1;
}
catch (WorkbookWriteException error)
{
    Console.WriteLine("ERROR DE ESCRITURA: " + error.Message);
    return 1;
}

static int PolicyRows(WorkbookSheet sheet)
{
    ExcelColumnResolution columns = ExcelColumnMap.Resolve(sheet.Headers, ["CEDULA ASOCIADO", "# PÓLIZA"]);

    if (!columns.IsComplete)
    {
        return 0;
    }

    string cedulaHeader = columns.Resolved["CEDULA ASOCIADO"];
    string polizaHeader = columns.Resolved["# PÓLIZA"];
    int count = 0;
    string? cedula = null;

    foreach (WorkbookRow row in sheet.Rows)
    {
        if (row.Has(cedulaHeader))
        {
            cedula = row.Value(cedulaHeader).Trim();
        }

        string poliza = row.Value(polizaHeader).Trim();

        if (cedula is not null && poliza.Length > 0 && poliza.All(char.IsAsciiDigit))
        {
            count++;
        }
    }

    return count;
}

static void PrintSample(string title, IEnumerable<string> lines)
{
    List<string> items = [.. lines];

    if (items.Count == 0)
    {
        return;
    }

    Console.WriteLine();
    Console.WriteLine(title);

    foreach (string item in items)
    {
        Console.WriteLine("  " + item);
    }
}

// Vacía cuota y total de las filas de póliza, solo en la copia de trabajo, para simular una planilla
// en blanco. Conserva el estilo de cada celda. Usa las columnas que ya resolvió el lector, porque los
// encabezados de este archivo son cadenas compartidas y leer el valor crudo devuelve el índice.
static int ClearPolicyValues(string path, WorkbookSheet sheet)
{
    string cedulaColumn = sheet.ColumnOf("CEDULA ASOCIADO");
    string polizaColumn = sheet.ColumnOf("# PÓLIZA");
    string cuotaColumn = sheet.ColumnOf("CUOTA MENSUAL");
    string totalColumn = sheet.ColumnOf("TOTAL MENSUAL POLIZA");

    if (polizaColumn.Length == 0 || cuotaColumn.Length == 0 || totalColumn.Length == 0)
    {
        Console.WriteLine($"  no se pudo vaciar: poliza='{polizaColumn}' cuota='{cuotaColumn}' total='{totalColumn}'");
        return 0;
    }

    _ = cedulaColumn;
    HashSet<int> policyRows = [];

    foreach (WorkbookRow row in sheet.Rows)
    {
        string poliza = row.Value("# PÓLIZA").Trim();

        if (poliza.Length > 0 && poliza.All(char.IsAsciiDigit))
        {
            policyRows.Add(row.RowNumber);
        }
    }

    using SpreadsheetDocument document = SpreadsheetDocument.Open(path, true);
    WorkbookPart workbookPart = document.WorkbookPart!;
    Sheet target = workbookPart.Workbook.Sheets!.Elements<Sheet>()
        .First(candidate => string.Equals(candidate.Name?.Value, sheet.SheetName, StringComparison.OrdinalIgnoreCase));
    WorksheetPart worksheetPart = (WorksheetPart)workbookPart.GetPartById(target.Id!.Value!);
    Worksheet worksheet = worksheetPart.Worksheet;
    SheetData sheetData = worksheet.GetFirstChild<SheetData>()!;

    int cleared = 0;

    foreach (Row row in sheetData.Elements<Row>())
    {
        if (row.RowIndex?.Value is not uint rowNumber || !policyRows.Contains((int)rowNumber))
        {
            continue;
        }

        foreach (Cell cell in row.Elements<Cell>())
        {
            string reference = cell.CellReference?.Value ?? string.Empty;
            string column = new([.. reference.TakeWhile(char.IsLetter)]);

            if (!string.Equals(column, cuotaColumn, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(column, totalColumn, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            cell.CellValue = null;
            cell.CellFormula = null;
            cell.InlineString = null;
            cell.DataType = null;
            cleared++;
        }
    }

    worksheet.Save();
    return cleared;
}
