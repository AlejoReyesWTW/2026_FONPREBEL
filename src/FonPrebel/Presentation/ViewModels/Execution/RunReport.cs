using System.Globalization;
using System.Text;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// Informe de la fase 2 que la pantalla Ejecución muestra después de calcular el llenado (S51): qué se leyó
/// de cada libro y qué se va a escribir, en palabras del negocio.
/// </summary>
/// <remarks>
/// Nombra los dos libros como los nombra el analista —BASE y PLANILLA—, cuenta las cuotas, los totales, las
/// combinaciones, las filas sin dato, los conflictos y los grupos que quedaron sin tocar (S55), y nombra el
/// motivo de cada fila y de cada grupo que no se completa. No afirma nada que el plan no diga.
/// </remarks>
internal static class RunReport
{
    internal static string Build(WorkbookSheet source, WorkbookSheet target, PlanillaFillPlan plan)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(plan);

        StringBuilder builder = new();

        builder.AppendLine(CultureInfo.InvariantCulture, $"BASE: hoja «{source.SheetName}», {Rows(source.Count)}.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"PLANILLA: hoja «{target.SheetName}», {Rows(target.Count)}.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Grupos en la PLANILLA: {MoneyText.Count(plan.Groups)}.");
        builder.AppendLine(
            CultureInfo.InvariantCulture,
            $"Grupos que quedan sin tocar: {MoneyText.Count(plan.UntouchedGroups.Count)}.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Cuotas a completar: {plan.Values.Count}.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Totales por grupo: {plan.Totals.Count}.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Combinaciones a crear: {Combinations(plan)}.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Filas sin dato en la BASE: {plan.Skipped.Count}.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Conflictos: {plan.Conflicts.Count}.");

        foreach (string issue in plan.BlockingIssues)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"  Falta: {issue}");
        }

        foreach (PlanillaFillSkip skip in plan.Skipped.Take(10))
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"  Fila {skip.RowNumber} sin dato: {skip.Reason}.");
        }

        foreach (PlanillaFillConflict conflict in plan.Conflicts.Take(10))
        {
            // El formato es sólo de presentación (S54): el conflicto ya está decidido por el cálculo y acá
            // sólo se muestran los dos importes como dinero, con dos decimales y separador de miles.
            builder.AppendLine(
                CultureInfo.InvariantCulture,
                $"  Fila {conflict.RowNumber} · {conflict.Header}: la PLANILLA dice {MoneyText.Format(conflict.CurrentValue)} y la BASE dice {MoneyText.Format(conflict.ExpectedValue)}.");
        }

        foreach (PlanillaFillUntouchedGroup group in plan.UntouchedGroups.Take(10))
        {
            builder.AppendLine(
                CultureInfo.InvariantCulture,
                $"  Grupo de la fila {group.FirstRow} (cédula {group.Cedula}, póliza {group.Poliza}) sin tocar: {group.Reason}.");
        }

        return builder.ToString();
    }

    /// <summary>Combinaciones verticales: un grupo de una sola fila no combina nada (Anexo C.5).</summary>
    internal static int Combinations(PlanillaFillPlan plan) =>
        plan.Merges.Count(merge => merge.FirstRow != merge.LastRow);

    /// <summary>Cantidad de filas en singular o plural, para no leer "1 filas".</summary>
    internal static string Rows(int count) =>
        $"{MoneyText.Count(count)} {(count == 1 ? "fila" : "filas")}";
}
