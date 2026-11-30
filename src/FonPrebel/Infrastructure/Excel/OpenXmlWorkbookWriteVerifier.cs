using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Application.Validation;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Verificación después de escribir (Anexo H.7, tarea A31): antes de reemplazar el original se relee el
/// archivo recién producido y se comprueba que esté lo planeado y que no haya cambiado nada más.
/// </summary>
/// <remarks>
/// <para>
/// Comprueba, en este orden: que cada cuota planeada sea el valor de su celda —releída con el mismo lector que
/// usa la aplicación y con la misma regla decimal, tolerancia de una millonésima—; que cada total sea la
/// fórmula planeada con su resultado en caché; que cada combinación planeada exista y abarque exactamente las
/// filas del grupo; que ninguna otra celda, ni la hoja editada ni las demás hojas, haya cambiado respecto
/// del original; y que las hojas del paquete escrito cumplan el esquema de Excel (A88).
/// </para>
/// <para>
/// El mensaje de cada falla dice qué celda o combinación y en qué hoja, porque es lo que el analista necesita
/// para decidir. Nunca lanza por una diferencia: la devuelve.
/// </para>
/// </remarks>
public sealed class OpenXmlWorkbookWriteVerifier : IWorkbookWriteVerifier
{
    private const int ReportedFailures = 10;

    private readonly IWorkbookReader _reader;

    /// <summary>Verificador con el lector de libros del producto.</summary>
    public OpenXmlWorkbookWriteVerifier()
        : this(new OpenXmlWorkbookReader())
    {
    }

    /// <summary>Verificador con un lector propio, para usar exactamente el mismo que lee los insumos.</summary>
    public OpenXmlWorkbookWriteVerifier(IWorkbookReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        _reader = reader;
    }

    /// <summary>
    /// Cuántas fallas se informan como máximo en el texto de una corrida.
    /// </summary>
    public static int MaximumReportedFailures => ReportedFailures;

    /// <inheritdoc />
    public WorkbookVerification Verify(
        string writtenPath,
        string originalPath,
        WorkbookSheet target,
        PlanillaFillPlan plan)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(plan);

        List<string> failures = [];
        WorkbookPartsMap written = WorkbookPartsMap.Open(writtenPath);
        WorkbookPartsMap original = WorkbookPartsMap.Open(originalPath);
        List<string> planned = PlannedReferences(target, plan);

        int cells = VerifyValues(writtenPath, target, plan, failures);
        int formulae = VerifyTotals(target, plan, written, failures);
        int merges = VerifyMerges(target, plan, written, failures);

        // Cuarta comprobación: nada fuera del plan haya cambiado, ni en la hoja editada ni en las demás.
        WorkbookUnchangedComparison.Verify(target, plan, planned, written, original, failures);

        // Quinta comprobación (A88): el paquete escrito pasa el esquema de Excel. Un libro fuera de esquema se
        // ve bien en las cuatro comprobaciones anteriores y Excel lo abre como «contenido dañado».
        failures.AddRange(OpenXmlWorksheetValidation.Failures(writtenPath));

        return new WorkbookVerification(cells, formulae, merges, failures);
    }

    /// <summary>Conteo de celdas a revisar: cuotas y totales. Es lo que la corrida informa como verificado.</summary>
    private int VerifyValues(
        string writtenPath,
        WorkbookSheet target,
        PlanillaFillPlan plan,
        List<string> failures)
    {
        if (plan.Values.Count == 0)
        {
            return 0;
        }

        WorkbookSheet written = _reader.ReadSheet(writtenPath, target.SheetName);
        Dictionary<int, WorkbookRow> rows = [];

        foreach (WorkbookRow row in written.Rows)
        {
            rows[row.RowNumber] = row;
        }

        int matched = 0;

        foreach (PlanillaFillValue value in plan.Values)
        {
            string reference = Reference(target, value.Header, value.RowNumber);

            if (!rows.TryGetValue(value.RowNumber, out WorkbookRow? row))
            {
                failures.Add($"La fila {value.RowNumber} de la hoja «{target.SheetName}» no existe en el archivo escrito.");
                continue;
            }

            string actual = row.Value(HeaderIn(written, value.Header)).Trim();

            if (AmountText.SameAmount(actual, value.Value.Trim()))
            {
                matched++;
                continue;
            }

            failures.Add(
                $"La celda {reference} de la hoja «{target.SheetName}» no quedó con el valor planeado: " +
                $"se esperaba {value.Value} y el archivo tiene «{actual}».");
        }

        return matched;
    }

    private static int VerifyTotals(
        WorkbookSheet target,
        PlanillaFillPlan plan,
        WorkbookPartsMap written,
        List<string> failures)
    {
        SheetParts? sheet = written.Sheet(target.SheetName);

        if (sheet is null)
        {
            if (plan.Totals.Count > 0)
            {
                failures.Add($"La hoja «{target.SheetName}» no existe en el archivo escrito.");
            }

            return 0;
        }

        string cuotaColumn = target.ColumnOf(OpenXmlWorkbookSheetEditor.CuotaHeader);
        int matched = 0;

        foreach (PlanillaFillValue total in plan.Totals)
        {
            string reference = Reference(target, total.Header, total.RowNumber);

            if (!sheet.Cells.TryGetValue(reference, out string? stored))
            {
                failures.Add($"La celda {reference} de la hoja «{target.SheetName}» no existe en el archivo escrito.");
                continue;
            }

            StoredCell cell = StoredCell.Parse(stored);
            (int first, int last) = OpenXmlWorkbookSheetEditor.RangeOf(total, plan);
            string expected = OpenXmlWorkbookSheetEditor.FormulaFor(cuotaColumn, first, last);

            if (!string.Equals(cell.Formula, expected, StringComparison.Ordinal))
            {
                failures.Add(
                    $"La celda {reference} de la hoja «{target.SheetName}» no quedó con la fórmula planeada: " +
                    $"se esperaba «{expected}» y el archivo tiene «{cell.Formula}».");
                continue;
            }

            if (!AmountText.SameAmount(cell.Value, total.Value))
            {
                failures.Add(
                    $"La celda {reference} de la hoja «{target.SheetName}» no quedó con el total planeado: " +
                    $"se esperaba {total.Value} y el archivo tiene «{cell.Value}».");
                continue;
            }

            matched++;
        }

        return matched;
    }

    private static int VerifyMerges(
        WorkbookSheet target,
        PlanillaFillPlan plan,
        WorkbookPartsMap written,
        List<string> failures)
    {
        SheetParts? sheet = written.Sheet(target.SheetName);
        int matched = 0;

        foreach (PlanillaFillMerge merge in plan.Merges)
        {
            if (merge.FirstRow >= merge.LastRow)
            {
                continue;
            }

            string column = target.ColumnOf(merge.Header);
            string reference = $"{column}{merge.FirstRow.ToString(CultureInfo.InvariantCulture)}:" +
                               $"{column}{merge.LastRow.ToString(CultureInfo.InvariantCulture)}";

            if (sheet is not null && sheet.Merges.Any(existing => WorkbookUnchangedComparison.SameRange(existing, column, merge)))
            {
                matched++;
                continue;
            }

            failures.Add(
                $"La combinación {reference} de la hoja «{target.SheetName}» no abarca exactamente las filas " +
                $"{merge.FirstRow} a {merge.LastRow} en el archivo escrito.");
        }

        return matched;
    }

    /// <summary>Referencias de las celdas que el plan escribe: son las únicas que pueden cambiar.</summary>
    private static List<string> PlannedReferences(WorkbookSheet target, PlanillaFillPlan plan)
    {
        List<string> references = [];

        foreach (PlanillaFillValue value in plan.Values.Concat(plan.Totals))
        {
            references.Add(Reference(target, value.Header, value.RowNumber));
        }

        return references;
    }

    private static string Reference(WorkbookSheet target, string header, int row) =>
        target.ColumnOf(header) + row.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Encabezado tal como está escrito en el archivo: el plan lo nombra normalizado, y la lectura se hace por
    /// el texto exacto de la hoja.
    /// </summary>
    private static string HeaderIn(WorkbookSheet sheet, string planned)
    {
        string normalized = ExcelColumnMap.Normalize(planned);

        return sheet.Headers.FirstOrDefault(header => ExcelColumnMap.Normalize(header) == normalized) ?? planned;
    }

    /// <summary>Celda guardada, descompuesta en su valor y su fórmula para comparar cada parte aparte.</summary>
    private readonly record struct StoredCell(string Value, string Formula)
    {
        internal static StoredCell Parse(string stored)
        {
            // El texto guardado es «tipo|valor» o «tipo|valor|fórmula»; el valor puede traer «|» de más, así
            // que se corta en tres partes y la fórmula se queda con el resto.
            string[] parts = stored.Split('|', 3);

            return parts.Length switch
            {
                3 => new StoredCell(parts[1], parts[2]),
                2 => new StoredCell(parts[1], string.Empty),
                _ => new StoredCell(string.Empty, string.Empty),
            };
        }
    }
}
