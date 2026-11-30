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
/// Grupo de póliza que quedó sin tocar por una incongruencia entre la BASE y la PLANILLA (S55): la fila donde
/// empieza, la cédula y la póliza que lo identifican, cuántas filas tiene y el motivo, contado como lo lee el
/// analista.
/// </summary>
/// <remarks>
/// <see cref="Rows"/> lo cuenta el cálculo, que es el único que conoce los grupos: la pantalla no vuelve a
/// agrupar nada para escribir la bitácora de incongruencias (S57).
/// </remarks>
public sealed record PlanillaFillUntouchedGroup(
    int FirstRow,
    string Cedula,
    string Poliza,
    int Rows,
    string Reason);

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
    /// <summary>Grupos de póliza que tiene la PLANILLA, se escriban o se dejen intactos (S55).</summary>
    public int Groups { get; init; }

    /// <summary>
    /// Grupos que se dejaron intactos, cada uno con su fila, su cédula, su póliza y su motivo (S55). Un grupo
    /// de esta lista no se tocó: no se escribió su cuota, ni su total, ni su combinación.
    /// </summary>
    public IReadOnlyList<PlanillaFillUntouchedGroup> UntouchedGroups { get; init; } = [];

    /// <summary>Grupos que quedaron completos: los de la PLANILLA menos los que se dejaron intactos.</summary>
    public int CompletedGroups => Math.Max(Groups - UntouchedGroups.Count, 0);

    /// <summary>Plan vacío y bloqueado, por ejemplo cuando falta una columna obligatoria.</summary>
    public static PlanillaFillPlan Blocked(IReadOnlyList<string> issues) =>
        new([], [], [], [], [], issues);

    /// <summary>Indica si hay algo que escribir.</summary>
    public bool HasWork => Values.Count > 0 || Totals.Count > 0 || Merges.Count > 0;

    /// <summary>
    /// Indica si el plan no se puede escribir: falta una columna obligatoria. Un grupo con incongruencia no
    /// bloquea el plan; se deja intacto y los demás se escriben (S55).
    /// </summary>
    public bool IsBlocked => BlockingIssues.Count > 0;
}
