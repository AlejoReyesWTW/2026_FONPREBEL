using FonPrebel.Domain.Enums;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Qué estados de lote y de ejecución se reanudan, en un solo lugar (§5 del diseño de datos y Anexo F.8).
/// Lo consultan la búsqueda de la ejecución recuperable, la reanudación y las pruebas de regresión.
/// </summary>
public static class BatchStatusRules
{
    /// <summary>
    /// Indica si el estado es terminal: el lote ya no tiene trabajo en curso y no se reanuda (Anexo F.8).
    /// <see cref="BatchStatus.CANCELADO_POR_ANALISTA"/> también lo es, y además descarta el lote (§2.27).
    /// <see cref="BatchStatus.TERMINADO_POR_ANALISTA"/> es terminal y conserva todo como quedó (§2.27 r2).
    /// </summary>
    public static bool IsTerminal(BatchStatus status) =>
        status is BatchStatus.COMPLETADO
            or BatchStatus.CANCELADO
            or BatchStatus.CANCELADO_POR_ANALISTA
            or BatchStatus.TERMINADO_POR_ANALISTA;

    /// <summary>
    /// Indica si una ejecución interrumpida todavía se puede reanudar (§5, paso 1):
    /// <see cref="BatchStatus.EJECUTANDO"/>, <see cref="BatchStatus.PAUSADO_POR_INCONSISTENCIA"/> o
    /// <see cref="BatchStatus.LISTO_PARA_REANUDAR"/>.
    /// </summary>
    public static bool IsRecoverable(BatchStatus status) =>
        status is BatchStatus.EJECUTANDO
            or BatchStatus.PAUSADO_POR_INCONSISTENCIA
            or BatchStatus.LISTO_PARA_REANUDAR;

    /// <summary>
    /// §2.27 regla 3: el lote se descartó porque el analista canceló su ejecución. No se reanuda, no se
    /// reprocesa, no se le envían correos y no se toca en ninguna ejecución posterior. La decisión se toma por
    /// el estado del lote y nunca por los archivos: el descarte (§2.28 regla 9) mueve los PDFs a la carpeta de
    /// descartados y devuelve la PLANILLA a como estaba.
    /// </summary>
    public static bool IsDiscarded(BatchStatus status) => status == BatchStatus.CANCELADO_POR_ANALISTA;

    /// <summary>
    /// §2.27 r2 y r5: el lote quedó terminado por el analista. Es terminal y conserva archivos y correos, pero no
    /// se reanuda ni se ofrece para enviar, reintentar o reprocesar.
    /// </summary>
    public static bool IsFinishedByAnalyst(BatchStatus status) => status == BatchStatus.TERMINADO_POR_ANALISTA;
}
