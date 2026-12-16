using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Escribe en el Consolidado 2 el plan calculado por <see cref="IPlanillaFillCalculator"/>
/// (Anexo H.6). Solo toca las celdas del plan: no agrega filas, no crea hojas y no modifica formatos.
/// </summary>
/// <remarks>
/// La escritura es segura por contrato, no por confianza (A32): primero se crea un respaldo verificado del
/// original, después se trabaja sobre un archivo temporal en la misma carpeta, después se verifica lo escrito
/// contra el plan (A31) y solo entonces se reemplaza el original en un solo paso. En cualquier falla el
/// original queda intacto y no se deja el temporal atrás.
/// </remarks>
public interface IWorkbookWriter
{
    /// <summary>
    /// Aplica el plan sobre el archivo, en la hoja indicada, con respaldo previo, escritura temporal y
    /// verificación posterior.
    /// Devuelve el detalle de lo que hizo y de lo que no pudo hacer.
    /// Lanza <see cref="WorkbookBackupException"/> si el respaldo no se pudo crear o verificar y
    /// <see cref="WorkbookWriteException"/> si la escritura o la verificación posterior fallaron.
    /// </summary>
    /// <param name="path">Libro que se va a escribir.</param>
    /// <param name="target">Hoja destino de la PLANILLA.</param>
    /// <param name="plan">Plan calculado que se aplica.</param>
    /// <param name="periodYear">Año del período de la PLANILLA: nombra la carpeta del respaldo.</param>
    /// <param name="periodMonth">Mes del período, de 1 a 12: nombra la carpeta del respaldo en dos dígitos.</param>
    WorkbookWriteResult Apply(string path, WorkbookSheet target, PlanillaFillPlan plan, int periodYear, int periodMonth);
}

/// <summary>
/// Resultado de escribir. <see cref="Applied"/> cuenta las celdas efectivamente modificadas;
/// <see cref="SkippedMerges"/> las combinaciones que ya existían o que se superponían con otra.
/// <see cref="Backup"/> y <see cref="Verification"/> son la prueba de la escritura segura: el respaldo creado
/// y la verificación que se hizo antes de reemplazar el original.
/// </summary>
public sealed record WorkbookWriteResult(
    int Applied,
    int Formulae,
    int Merged,
    IReadOnlyList<string> SkippedMerges,
    WorkbookBackupResult? Backup = null,
    WorkbookVerification? Verification = null)
{
    /// <summary>Resumen de una línea para la bitácora.</summary>
    public string Summary =>
        $"celdas escritas: {Applied}, fórmulas: {Formulae}, combinaciones creadas: {Merged}, combinaciones omitidas: {SkippedMerges.Count}";
}

/// <summary>Error al escribir el libro, con el motivo en español para la bitácora y la pantalla.</summary>
/// <remarks>
/// De acá hereda <see cref="WorkbookBackupException"/>, para que una escritura detenida por el respaldo se
/// informe por el mismo camino que una escritura detenida por cualquier otro motivo.
/// </remarks>
public class WorkbookWriteException : Exception
{
    public WorkbookWriteException(string message) : base(message)
    {
    }

    public WorkbookWriteException(string message, Exception inner) : base(message, inner)
    {
    }
}
