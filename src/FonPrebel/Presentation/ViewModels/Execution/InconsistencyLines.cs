using FonPrebel.Application.Interfaces;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// Texto de cada incongruencia entre la BASE y la PLANILLA (S57 y §2.29 reglas 4 y 6), tal como lo lee el
/// analista en la bitácora: el archivo y la hoja, la fila, la cédula, la póliza, cuántas filas tiene el grupo y
/// el motivo, y qué se hizo con el bloque. También el detalle de cada valor que no coincide y de cada fila que
/// quedó sin completar, para que nada se descarte en silencio.
/// </summary>
/// <remarks>
/// Sólo arma texto: la cantidad de filas y el motivo vienen del cálculo, que es el que conoce los grupos, y los
/// importes se muestran con el formato de dinero de <see cref="MoneyText"/>. No se abre ningún archivo ni se
/// reagrupa nada acá.
/// </remarks>
internal static class InconsistencyLines
{
    /// <summary>
    /// Todas las líneas de la corrida, en este orden: los valores que no coinciden, los grupos que quedaron sin
    /// tocar y las filas que no se completaron. Es el orden en que también quedan en <c>ejecucion.log</c>.
    /// </summary>
    internal static IReadOnlyList<string> From(string planillaSheet, PlanillaFillPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        List<string> lines = [];

        lines.AddRange(plan.Conflicts.Select(conflict => OfConflict(planillaSheet, conflict)));
        lines.AddRange(plan.UntouchedGroups.Select(group => Of(planillaSheet, group)));
        lines.AddRange(plan.Skipped.Select(skip => OfSkippedRow(planillaSheet, skip)));

        return lines;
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

    /// <summary>
    /// Línea de un valor distinto: los dos importes se muestran como dinero, porque es lo que el analista tiene
    /// que comparar para corregir el archivo (S54).
    /// </summary>
    internal static string OfConflict(string planillaSheet, PlanillaFillConflict conflict)
    {
        ArgumentNullException.ThrowIfNull(conflict);

        return $"PLANILLA «{planillaSheet}» fila {conflict.RowNumber} · {conflict.Header}: la PLANILLA dice " +
               $"{MoneyText.Format(conflict.CurrentValue)} y la BASE dice {MoneyText.Format(conflict.ExpectedValue)}. " +
               "Se dejó el bloque sin modificar.";
    }

    /// <summary>Línea de una fila que no se pudo completar, con su número de fila y el motivo.</summary>
    internal static string OfSkippedRow(string planillaSheet, PlanillaFillSkip skip)
    {
        ArgumentNullException.ThrowIfNull(skip);

        return $"PLANILLA «{planillaSheet}» fila {skip.RowNumber}: no se completó — {ContinuedReason(skip.Reason)}.";
    }

    /// <summary>Cantidad de filas del grupo, en singular o plural, para no leer "1 filas".</summary>
    private static string RowsOf(int rows) => rows == 1 ? "1 fila" : $"{rows} filas";

    /// <summary>
    /// El motivo lo escribe el cálculo como una frase suelta y acá va en medio de la línea, así que pasa a
    /// minúscula inicial; si empieza con una sigla o un nombre propio en mayúsculas, se deja como está. El punto
    /// final lo pone esta línea: el motivo nunca deja dos puntos seguidos (S54).
    /// </summary>
    private static string ContinuedReason(string reason)
    {
        string text = reason.Trim().TrimEnd('.');

        return text.Length > 1 && char.IsUpper(text[0]) && char.IsLower(text[1])
            ? char.ToLowerInvariant(text[0]) + text[1..]
            : text;
    }
}
