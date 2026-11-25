using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Calcula qué hay que escribir en el Consolidado 2 a partir del Consolidado 1 (Anexo H.5).
/// Es un cálculo puro: no abre archivos, no escribe nada y no depende del reloj ni del entorno.
/// </summary>
public interface IPlanillaFillCalculator
{
    /// <summary>
    /// Construye el plan de llenado. Si <see cref="PlanillaFillPlan.BlockingIssues"/> no está vacío,
    /// faltan columnas obligatorias y no hay nada que escribir.
    /// </summary>
    PlanillaFillPlan Build(WorkbookSheet source, WorkbookSheet target);
}

/// <summary>Una celda que se va a escribir, con el número de fila real del archivo.</summary>
public sealed record PlanillaFillValue(int RowNumber, string Header, string Value);

/// <summary>
/// Combinación vertical que abarca un grupo de póliza. Cuando <see cref="FirstRow"/> y
/// <see cref="LastRow"/> son iguales no se combina nada (Anexo C.5).
/// </summary>
public sealed record PlanillaFillMerge(int FirstRow, int LastRow, string Header);

/// <summary>Motivo por el que una fila no se completa, para la bitácora (Anexo H.5.6).</summary>
public sealed record PlanillaFillSkip(int RowNumber, string Reason);

/// <summary>Celda que ya trae un valor distinto al del Consolidado 1: no se sobrescribe (Anexo H.5.5).</summary>
public sealed record PlanillaFillConflict(int RowNumber, string Header, string CurrentValue, string ExpectedValue);

/// <summary>
/// Resultado del cálculo. <see cref="Values"/> son las cuotas, <see cref="Totals"/> son las celdas
/// ancla del total por grupo y <see cref="Merges"/> los rangos a combinar.
/// </summary>
public sealed record PlanillaFillPlan(
    IReadOnlyList<PlanillaFillValue> Values,
    IReadOnlyList<PlanillaFillValue> Totals,
    IReadOnlyList<PlanillaFillMerge> Merges,
    IReadOnlyList<PlanillaFillSkip> Skipped,
    IReadOnlyList<PlanillaFillConflict> Conflicts,
    IReadOnlyList<string> BlockingIssues)
{
    /// <summary>Plan vacío y bloqueado, por ejemplo cuando falta una columna obligatoria.</summary>
    public static PlanillaFillPlan Blocked(IReadOnlyList<string> issues) =>
        new([], [], [], [], [], issues);

    /// <summary>Indica si hay algo que escribir.</summary>
    public bool HasWork => Values.Count > 0 || Totals.Count > 0 || Merges.Count > 0;

    /// <summary>Indica si el plan no se puede aplicar por completo.</summary>
    public bool IsBlocked => BlockingIssues.Count > 0 || Conflicts.Count > 0;
}
