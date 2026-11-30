using System.Globalization;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Cuarta comprobación de la verificación posterior a la escritura (Anexo H.7.4 y tarea A31): nada fuera del
/// plan cambió. Se compara celda por celda —tipo, valor y fórmula— y combinación por combinación contra el
/// original, en la hoja editada y en todas las demás.
/// </summary>
/// <remarks>
/// Compara datos, no XML: el paquete se reserializa completo al guardar y las marcas de tiempo del libro
/// cambian siempre, así que una comparación de bytes informaría diferencias que no son de datos. Y al revés,
/// una diferencia de datos no puede quedar tapada por un cambio de formato.
/// </remarks>
internal static class WorkbookUnchangedComparison
{
    /// <summary>Agrega a <paramref name="failures"/> cada celda o combinación que cambió fuera del plan.</summary>
    internal static void Verify(
        WorkbookSheet target,
        PlanillaFillPlan plan,
        IReadOnlyCollection<string> plannedReferences,
        WorkbookPartsMap written,
        WorkbookPartsMap original,
        List<string> failures)
    {
        HashSet<string> planned = new(plannedReferences, StringComparer.OrdinalIgnoreCase);

        foreach (string name in original.SheetNames)
        {
            SheetParts? before = original.Sheet(name);
            SheetParts? after = written.Sheet(name);

            if (before is null)
            {
                continue;
            }

            if (after is null)
            {
                failures.Add($"La hoja «{name}» se perdió en el archivo escrito.");
                continue;
            }

            bool edited = string.Equals(name, target.SheetName, StringComparison.OrdinalIgnoreCase);

            CompareCells(name, before, after, edited ? planned : null, failures);
            CompareMerges(name, target, plan, before, after, edited, failures);
        }

        foreach (string name in written.SheetNames)
        {
            if (original.Sheet(name) is null)
            {
                failures.Add($"La hoja «{name}» apareció en el archivo escrito y no estaba en el original.");
            }
        }
    }

    /// <summary>
    /// Indica si el rango combinado es exactamente el del plan, en la misma columna y con las mismas filas.
    /// </summary>
    internal static bool SameRange(string reference, string column, PlanillaFillMerge merge)
    {
        string[] parts = reference.Split(':');

        if (parts.Length != 2)
        {
            return false;
        }

        return string.Equals(ColumnOf(parts[0]), column, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(ColumnOf(parts[1]), column, StringComparison.OrdinalIgnoreCase) &&
               RowOf(parts[0]) == merge.FirstRow &&
               RowOf(parts[1]) == merge.LastRow;
    }

    private static void CompareCells(
        string sheetName,
        SheetParts before,
        SheetParts after,
        HashSet<string>? plannedReferences,
        List<string> failures)
    {
        foreach ((string reference, string stored) in before.Cells)
        {
            if (plannedReferences is not null && plannedReferences.Contains(reference))
            {
                continue;
            }

            if (!after.Cells.TryGetValue(reference, out string? now))
            {
                failures.Add($"La celda {reference} de la hoja «{sheetName}» desapareció del archivo escrito.");
                continue;
            }

            if (!string.Equals(stored, now, StringComparison.Ordinal))
            {
                failures.Add(
                    $"La celda {reference} de la hoja «{sheetName}» cambió y no estaba en el plan: " +
                    $"antes «{stored}» y ahora «{now}».");
            }
        }

        foreach (string reference in after.Cells.Keys)
        {
            if (before.Cells.ContainsKey(reference) || (plannedReferences?.Contains(reference) ?? false))
            {
                continue;
            }

            failures.Add($"La celda {reference} de la hoja «{sheetName}» apareció en el archivo escrito y no estaba en el plan.");
        }
    }

    private static void CompareMerges(
        string sheetName,
        WorkbookSheet target,
        PlanillaFillPlan plan,
        SheetParts before,
        SheetParts after,
        bool edited,
        List<string> failures)
    {
        foreach (string merge in before.Merges)
        {
            if (after.Merges.Contains(merge, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            // A79: la combinación del grupo se corrige a sus filas exactas cuando no coincidía. Una combinación
            // reemplazada por la del plan, en la misma columna y sobre las mismas filas, no se perdió: se ajustó.
            if (edited && SupersededByPlan(merge, target, plan))
            {
                continue;
            }

            failures.Add($"La combinación {merge} de la hoja «{sheetName}» se perdió en el archivo escrito.");
        }

        foreach (string merge in after.Merges)
        {
            if (before.Merges.Contains(merge, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            bool planned = edited && plan.Merges.Any(candidate =>
                SameRange(merge, target.ColumnOf(candidate.Header), candidate));

            if (!planned)
            {
                failures.Add($"La hoja «{sheetName}» ganó la combinación {merge} y el plan no la incluye.");
            }
        }
    }

    /// <summary>
    /// Indica si una combinación que desapareció fue reemplazada por la del plan: misma columna y filas que se
    /// cruzan con las del grupo. Es cómo se corrige la combinación del grupo (A79), no una combinación perdida.
    /// </summary>
    private static bool SupersededByPlan(string reference, WorkbookSheet target, PlanillaFillPlan plan)
    {
        string[] parts = reference.Split(':');

        if (parts.Length != 2)
        {
            return false;
        }

        string column = ColumnOf(parts[0]);
        int first = RowOf(parts[0]);
        int last = RowOf(parts[1]);

        return plan.Merges.Any(candidate =>
            string.Equals(target.ColumnOf(candidate.Header), column, StringComparison.OrdinalIgnoreCase) &&
            first <= candidate.LastRow &&
            last >= candidate.FirstRow);
    }

    private static string ColumnOf(string reference)
    {
        string letters = new([.. reference.TakeWhile(char.IsAsciiLetter)]);

        return letters.ToUpperInvariant();
    }

    private static int RowOf(string reference)
    {
        string digits = new([.. reference.Where(char.IsAsciiDigit)]);

        return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out int row) ? row : 0;
    }
}
