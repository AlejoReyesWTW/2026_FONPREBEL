using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Application.Validation;
using FonPrebel.Infrastructure.Excel;

// Ensayo del llenado del Consolidado 2 (Anexo H). Lee los dos libros, calcula el plan y lo muestra.
// NO escribe sobre ningún archivo: abre los libros en modo lectura y termina.

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args.Length < 4)
{
    Console.WriteLine("Uso:");
    Console.WriteLine("  FonPrebel.Ensayo \"<ruta Consolidado 1>\" \"<hoja>\" \"<ruta Consolidado 2>\" \"<hoja>\"");
    Console.WriteLine();
    Console.WriteLine("Ejemplo:");
    Console.WriteLine("  FonPrebel.Ensayo \"BASE DE ASEGURADOS CONSOLIDADA TODAS LAS PÓLIZAS_2026.xlsx\" AGOSTO \"FINAL PLANILLA ... .xlsx\" \"AGOSTO 2026\"");
    return 2;
}

string sourcePath = args[0];
string sourceSheet = args[1];
string targetPath = args[2];
string targetSheet = args[3];

OpenXmlWorkbookReader reader = new();
PlanillaFillCalculator calculator = new();

try
{
    Console.WriteLine("ENSAYO — no se escribe ningún archivo");
    Console.WriteLine(new string('-', 78));

    IReadOnlyList<string> sourceSheets = reader.ListSheets(sourcePath);
    IReadOnlyList<string> targetSheets = reader.ListSheets(targetPath);

    Console.WriteLine($"Consolidado 1: {Path.GetFileName(sourcePath)}");
    Console.WriteLine($"  hojas: {string.Join(" · ", sourceSheets)}");

    Console.WriteLine($"Consolidado 2: {Path.GetFileName(targetPath)}");
    Console.WriteLine($"  hojas: {string.Join(" · ", targetSheets)}");
    Console.WriteLine(new string('-', 78));

    WorkbookSheet source = reader.ReadSheet(sourcePath, sourceSheet);
    WorkbookSheet target = reader.ReadSheet(targetPath, targetSheet);

    Console.WriteLine($"Hoja leída del Consolidado 1: \"{source.SheetName}\" — {source.Count} filas, {PolicyRows(source)} de póliza");
    Console.WriteLine($"  columnas: {string.Join(" | ", source.Headers)}");
    Console.WriteLine($"Hoja leída del Consolidado 2: \"{target.SheetName}\" — {target.Count} filas, {PolicyRows(target)} de póliza");
    Console.WriteLine($"  columnas: {string.Join(" | ", target.Headers)}");
    Console.WriteLine($"  normalizadas: {string.Join(" | ", target.Headers.Select(h => "[" + ExcelColumnMap.Normalize(h) + "]"))}");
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
    Console.WriteLine($"  cuotas a completar:      {plan.Values.Count}");
    Console.WriteLine($"  totales por grupo:       {plan.Totals.Count}");
    Console.WriteLine($"  celdas a combinar:       {plan.Merges.Count(m => m.FirstRow != m.LastRow)}");
    Console.WriteLine($"  filas sin dato de origen: {plan.Skipped.Count}");
    Console.WriteLine($"  conflictos:              {plan.Conflicts.Count}");

    PrintSample("FILAS SIN DATO (primeras 10)", plan.Skipped.Select(skip => $"fila {skip.RowNumber}: {skip.Reason}"));
    PrintSample("CONFLICTOS (primeros 10)", plan.Conflicts.Select(conflict =>
        $"fila {conflict.RowNumber} [{conflict.Header}]: el archivo dice {conflict.CurrentValue} y el consolidado {conflict.ExpectedValue}"));

    Console.WriteLine(new string('-', 78));
    Console.WriteLine("ENSAYO TERMINADO — no se modificó ningún archivo.");
    return plan.Conflicts.Count > 0 ? 1 : 0;
}
catch (WorkbookReadException error)
{
    Console.WriteLine("ERROR: " + error.Message);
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
