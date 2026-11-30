using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Application.Validation;
using FonPrebel.Infrastructure.Excel;

// Ensayo del llenado del Consolidado 2 (Anexo H).
//
//   Sin banderas: lee los dos libros y muestra qué escribiría. No modifica nada.
//   --escribir:   escribe el llenado en el Consolidado 2 indicado.
//
// La herramienta escribe sobre la ruta que se le da, y el escritor crea siempre un respaldo verificado
// antes de escribir: copia el libro completo en la carpeta Respaldo, junto al original, y comprueba que la
// copia tenga el mismo tamaño y el mismo sha256. Si el respaldo no se puede crear o no coincide, no se
// escribe nada y el original queda intacto.

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

string[] flags = [.. args.Where(argument => argument.StartsWith("--", StringComparison.Ordinal))];
string[] values = [.. args.Where(argument => !argument.StartsWith("--", StringComparison.Ordinal))];

if (values.Length < 4)
{
    Console.WriteLine("Uso:");
    Console.WriteLine("  FonPrebel.Ensayo \"<Consolidado 1>\" \"<hoja>\" \"<Consolidado 2>\" \"<hoja>\" [--escribir]");
    Console.WriteLine();
    Console.WriteLine("  sin bandera   informa qué escribiría, sin tocar nada");
    Console.WriteLine("  --escribir    escribe el llenado en el Consolidado 2, pidiendo confirmación");
    Console.WriteLine("  --si          no pregunta nada y escribe directo (para automatizar)");
    return 2;
}

bool write = flags.Contains("--escribir");
string sourcePath = values[0];
string sourceSheet = values[1];
string targetPath = values[2];
string targetSheet = values[3];

if (write && string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase))
{
    Console.WriteLine("El Consolidado 1 y el Consolidado 2 son el mismo archivo: no se escribe.");
    return 2;
}

OpenXmlWorkbookReader reader = new();
OpenXmlWorkbookWriter writer = new();
PlanillaFillCalculator calculator = new();

try
{
    Console.WriteLine(write ? "LLENADO — escribe sobre el Consolidado 2 indicado" : "ENSAYO — solo informa, no escribe");
    Console.WriteLine(new string('-', 78));

    WorkbookSheet source = reader.ReadSheet(sourcePath, sourceSheet);
    WorkbookSheet target = reader.ReadSheet(targetPath, targetSheet);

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

    Console.WriteLine("QUÉ SE ESCRIBE");
    Console.WriteLine($"  cuotas a completar:       {plan.Values.Count}");
    Console.WriteLine($"  totales por grupo:        {plan.Totals.Count}");
    Console.WriteLine($"  celdas a combinar:        {plan.Merges.Count(merge => merge.FirstRow != merge.LastRow)}");
    Console.WriteLine($"  filas sin dato de origen: {plan.Skipped.Count}");
    Console.WriteLine($"  conflictos:               {plan.Conflicts.Count}");
    PrintSample("FILAS SIN DATO (primeras 10)", plan.Skipped.Select(skip => skip.Reason));
    PrintSample("CONFLICTOS (primeros 10)", plan.Conflicts.Select(conflict =>
        $"fila {conflict.RowNumber} [{conflict.Header}]: el archivo dice {conflict.CurrentValue} y el consolidado {conflict.ExpectedValue}"));

    if (!write)
    {
        Console.WriteLine();
        Console.WriteLine("No se escribió nada. Para escribirlo, agregá --escribir.");
        return 0;
    }

    if (plan.Conflicts.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine("NO SE ESCRIBIÓ: hay conflictos. Una celda con un valor distinto no se sobrescribe (Anexo H.5.5).");
        return 1;
    }

    Console.WriteLine(new string('-', 78));
    Console.WriteLine("Archivo a escribir: " + Path.GetFullPath(targetPath));

    if (!flags.Contains("--si"))
    {
        Console.Write("¿Escribir el llenado en ese archivo? Las celdas de póliza se van a completar y antes se crea un respaldo verificado en la carpeta Respaldo, junto al original. (s/N): ");
        string? answer = Console.ReadLine();

        if (!string.Equals(answer?.Trim(), "s", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(answer?.Trim(), "si", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(answer?.Trim(), "sí", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("Cancelado. No se escribió nada.");
            return 0;
        }
    }

    WorkbookWriteResult result = writer.Apply(targetPath, target, plan);
    Console.WriteLine("ESCRITO: " + result.Summary);

    foreach (string skipped in result.SkippedMerges)
    {
        Console.WriteLine("  combinación omitida: " + skipped);
    }

    Console.WriteLine("Archivo: " + Path.GetFullPath(targetPath));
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
