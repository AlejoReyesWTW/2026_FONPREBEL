using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Escribe en el Consolidado 2 el plan calculado por <see cref="IPlanillaFillCalculator"/>
/// (Anexo H.6). Solo toca las celdas del plan: no agrega filas, no crea hojas y no modifica formatos.
/// </summary>
public interface IWorkbookWriter
{
    /// <summary>
    /// Aplica el plan sobre el archivo, en la hoja indicada.
    /// Devuelve el detalle de lo que hizo y de lo que no pudo hacer.
    /// </summary>
    WorkbookWriteResult Apply(string path, WorkbookSheet target, PlanillaFillPlan plan);
}

/// <summary>
/// Resultado de escribir. <see cref="Applied"/> cuenta las celdas efectivamente modificadas;
/// <see cref="SkippedMerges"/> las combinaciones que ya existían o que se superponían con otra.
/// </summary>
public sealed record WorkbookWriteResult(
    int Applied,
    int Formulae,
    int Merged,
    IReadOnlyList<string> SkippedMerges)
{
    /// <summary>Resumen de una línea para la bitácora.</summary>
    public string Summary =>
        $"celdas escritas: {Applied}, fórmulas: {Formulae}, combinaciones creadas: {Merged}, combinaciones omitidas: {SkippedMerges.Count}";
}

/// <summary>Error al escribir el libro, con el motivo en español para la bitácora y la pantalla.</summary>
public sealed class WorkbookWriteException : Exception
{
    public WorkbookWriteException(string message) : base(message)
    {
    }

    public WorkbookWriteException(string message, Exception inner) : base(message, inner)
    {
    }
}
