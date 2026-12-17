namespace FonPrebel.Domain.Enums;

/// <summary>
/// Estado del lote y de cada ejecución (§4.1). Los nombres son literales del Anexo F.3 del spec, por
/// eso quedan en español: son estados que el analista ve en la interfaz.
/// </summary>
public enum BatchStatus
{
    /// <summary>El lote existe y no tiene trabajo en curso.</summary>
    LISTO,

    /// <summary>Una ejecución del lote está en curso.</summary>
    EJECUTANDO,

    /// <summary>Se detectó una inconsistencia en las entradas y el proceso espera al analista.</summary>
    PAUSADO_POR_INCONSISTENCIA,

    /// <summary>Se están recalculando las huellas de los archivos de entrada (Anexo F).</summary>
    VALIDANDO_RECUPERACION,

    /// <summary>Las entradas coinciden y el lote puede reanudarse.</summary>
    LISTO_PARA_REANUDAR,

    /// <summary>Las cinco fases terminaron.</summary>
    COMPLETADO,

    /// <summary>La ejecución interrumpida se canceló al abrir la aplicación (Anexo F.10).</summary>
    CANCELADO,

    /// <summary>
    /// El analista canceló la corrida en curso y el lote se descarta (§2.27): no se reanuda, no se reprocesa y
    /// no se toca en ninguna corrida posterior. Es distinto de <see cref="CANCELADO"/>, que cubre la ejecución
    /// interrumpida que se cancela al abrir la aplicación (Anexo F.10).
    /// </summary>
    CANCELADO_POR_ANALISTA,

    /// <summary>
    /// El analista detuvo la corrida aquí y el lote queda terminado por el analista (§2.27 r2 y r5): se conserva
    /// todo como quedó —la PLANILLA, los PDFs y los correos ya enviados—, no se reanuda, no se le envían más
    /// correos y no se toca en ninguna corrida posterior.
    /// </summary>
    TERMINADO_POR_ANALISTA,
}
