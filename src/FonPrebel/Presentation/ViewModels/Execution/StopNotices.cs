namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// §2.27 «Las dos paradas»: los textos de «Detener aquí», la parada que corta la tanda sin borrar ni mover nada.
/// El modal de «Cancelar y deshacer» vive en constantes públicas de <see cref="ExecutionViewModel"/> porque es el
/// texto aprobado que se prueba directo.
/// </summary>
/// <remarks>
/// Va aparte de <see cref="ExecutionNotices"/> para no seguir creciendo un archivo que ya está en el límite de S2
/// y para que la parada que no toca archivos tenga su propio vocabulario: no dice «descarta archivos» ni «restaura».
/// </remarks>
internal static class StopNotices
{
    /// <summary>Motivo con el que se cierra la fase que estaba en curso al detenerse aquí (§2.27 regla 4).</summary>
    internal const string StopHereReason =
        "El analista detuvo la corrida aquí: la fase quedó cerrada sin terminar y el lote queda CANCELADO_POR_ANALISTA, " +
        "sin borrar ni mover archivos.";

    /// <summary>Aviso al pedir la parada: se atiende al terminar el paso actual, sin tocar archivos.</summary>
    internal const string StopHereRequestedNotice =
        "Pediste detener la corrida aquí: se detendrá al terminar el paso actual, sin borrar ni mover archivos ni interrumpir la escritura.";

    /// <summary>Tooltip de «Detener aquí» cuando hay una ejecución en curso.</summary>
    internal const string StopHereExplanation =
        "Detiene la corrida al terminar el paso actual sin borrar ni mover nada: la PLANILLA queda como quedó escrita, " +
        "los PDFs quedan donde están y lo ya enviado queda enviado. El lote queda como CANCELADO_POR_ANALISTA y no se reanuda.";

    /// <summary>Tooltip de «Detener aquí» cuando no hay ninguna ejecución en curso.</summary>
    internal const string StopHereUnavailable = "No hay ninguna ejecución en curso para detener.";

    /// <summary>Resultado de la corrida detenida aquí, con su lote a la vista y sin adornos.</summary>
    internal static string StopHereOutcome(string batchCode) =>
        (string.IsNullOrWhiteSpace(batchCode)
            ? "Detuviste la corrida aquí: el lote"
            : $"Detuviste la corrida aquí: el lote {batchCode}") +
        " quedó cancelado por el analista y no se reanuda. No se borró ni se movió ningún archivo: " +
        "la PLANILLA quedó como quedó escrita, los PDFs siguen donde están y los correos ya enviados quedan enviados; " +
        "el resto queda pendiente. Ya puedes iniciar una ejecución nueva.";

    /// <summary>Resultado de la corrida detenida antes de que su lote quedara registrado.</summary>
    internal const string StopHereWithoutBatchOutcome =
        "Detuviste la corrida antes de que su lote quedara registrado: no se escribió nada y ya puedes iniciar una corrida nueva.";

    /// <summary>La parada se atendió pero el lote no se pudo guardar con su estado: no se afirma que quedó cerrado.</summary>
    internal static string StopHereNotRecorded(string batchCode, string reason) =>
        $"Detuviste la corrida aquí, pero no se pudo dejar el lote {batchCode} como cancelado por el analista: " +
        $"{reason.Trim()} Revisa el apartado de Logs.";
}
