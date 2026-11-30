using FonPrebel.Application.Interfaces;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// Texto de cada incongruencia entre la BASE y la PLANILLA (S57), tal como lo lee el analista en la bitácora:
/// el archivo y la hoja, la fila, la cédula, la póliza, cuántas filas tiene el grupo y el motivo, y qué se hizo
/// con el bloque.
/// </summary>
/// <remarks>
/// Sólo arma texto: la cantidad de filas y el motivo vienen del cálculo, que es el que conoce los grupos, y no
/// se abre ningún archivo ni se reagrupa nada acá.
/// </remarks>
internal static class InconsistencyLines
{
    /// <summary>Una línea por cada grupo que quedó sin tocar, en el orden de la PLANILLA.</summary>
    internal static IReadOnlyList<string> From(string planillaSheet, PlanillaFillPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        return [.. plan.UntouchedGroups.Select(group => Of(planillaSheet, group))];
    }

    /// <summary>
    /// Línea de un grupo sin tocar:
    /// <c>PLANILLA «AGOSTO 2026» fila 131 (cédula 32704601, póliza 195890269, 2 filas): no se completó — ….
    /// Se dejó el bloque sin modificar.</c>
    /// </summary>
    internal static string Of(string planillaSheet, PlanillaFillUntouchedGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return $"PLANILLA «{planillaSheet}» fila {group.FirstRow} (cédula {group.Cedula}, " +
               $"póliza {group.Poliza}, {RowsOf(group.Rows)}): no se completó — {ContinuedReason(group.Reason)}. " +
               "Se dejó el bloque sin modificar.";
    }

    /// <summary>Cantidad de filas del grupo, en singular o plural, para no leer "1 filas".</summary>
    private static string RowsOf(int rows) => rows == 1 ? "1 fila" : $"{rows} filas";

    /// <summary>
    /// El motivo lo escribe el cálculo como una frase suelta y acá va en medio de la línea, así que pasa a
    /// minúscula inicial; si empieza con una sigla o un nombre propio en mayúsculas, se deja como está.
    /// </summary>
    private static string ContinuedReason(string reason) =>
        reason.Length > 1 && char.IsUpper(reason[0]) && char.IsLower(reason[1])
            ? char.ToLowerInvariant(reason[0]) + reason[1..]
            : reason;
}
