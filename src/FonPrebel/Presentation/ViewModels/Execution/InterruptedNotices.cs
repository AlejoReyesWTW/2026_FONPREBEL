using FonPrebel.Application.Interfaces;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// T3: los textos de la corrida interrumpida. Dicen en español llano que el lote quedó «En ejecución» sin ningún
/// proceso vivo, dónde se detuvo y que hay dos salidas —reanudar validando los dos archivos, o cancelar—, sin
/// nombrar mecanismos internos ni pedirle al analista que toque la base (S40 y Anexo F.10).
/// </summary>
/// <remarks>
/// Va aparte de <see cref="ExecutionNotices"/> para no cambiar los textos de la cancelación de una corrida viva
/// (§2.27): son dos situaciones distintas y el analista las lee distintas.
/// </remarks>
internal static class InterruptedNotices
{
    /// <summary>Título de la tarjeta que ofrece las dos salidas.</summary>
    internal const string Title = "Una corrida quedó a medias.";

    /// <summary>Acción de reanudar: es la validación de huellas del Anexo F.10, no una corrida nueva.</summary>
    internal const string ResumeLabel = "Reanudar";

    /// <summary>Acción de cancelar el lote interrumpido.</summary>
    internal const string CancelLabel = "Cancelar el lote";

    /// <summary>Qué hace cancelar, para el tooltip que también se lee deshabilitado.</summary>
    internal const string CancelToolTip =
        "Cierra la fase donde se detuvo y descarta el lote: no se reanuda, no se reprocesa y no se le envían correos.";

    /// <summary>
    /// Qué pasó, dónde se detuvo y cuáles son las dos salidas. No afirma que la aplicación pueda continuar sola: el
    /// Anexo F.7 deja la reanudación en manos del analista.
    /// </summary>
    internal static string Detail(InterruptedExecution interrupted)
    {
        ArgumentNullException.ThrowIfNull(interrupted);

        return
            $"El lote {interrupted.BatchCode} quedó marcado como «En ejecución» y el proceso que lo estaba " +
            $"corriendo ya no está. {Stopped(interrupted)} Reanuda para validar los dos archivos y dejar el lote " +
            "listo, o cancela para descartarlo.";
    }

    /// <summary>
    /// Por qué el play está bloqueado mientras la corrida interrumpida no se resuelva: nombra el lote y las dos
    /// salidas, así el botón no queda inerte sin explicación (§2.26).
    /// </summary>
    internal static string StartBlockedByInterrupted(string batchCode) =>
        $"El lote {batchCode} quedó en ejecución sin ningún proceso vivo: elige Reanudar o Cancelar el lote antes " +
        "de iniciar otra corrida.";

    /// <summary>Título del modal que confirma la cancelación de la corrida interrumpida.</summary>
    internal const string CancelConfirmationTitle = "Cancelar la corrida interrumpida";

    /// <summary>
    /// §2.27, última regla de la spec 0.29: el botón que descarta el lote dice lo que hace, no «Cancelar».
    /// </summary>
    internal const string CancelConfirmLabel = "Sí, descartar el lote";

    /// <summary>§2.27, última regla de la spec 0.29: el botón que conserva el lote dice lo que hace.</summary>
    internal const string CancelDeclineLabel = "No, dejarlo";

    /// <summary>
    /// El modal dice qué se está por hacer con este lote y con la aplicación: la fase se cierra, el lote se
    /// descarta y no se borra ningún archivo (§2.27 regla 8, Anexo F.10).
    /// </summary>
    internal static string CancelConfirmation(InterruptedExecution interrupted)
    {
        ArgumentNullException.ThrowIfNull(interrupted);

        return
            $"La corrida del lote {interrupted.BatchCode} se interrumpió: el proceso que la estaba haciendo ya no " +
            "está.\n\n" +
            $"Al cancelarla, {Lowered(Stopped(interrupted))} y el lote queda como CANCELADO_POR_ANALISTA: se " +
            "descarta, no se reanuda, no se vuelve a procesar y no se le envían correos.\n\n" +
            "La aplicación no borra archivos: la PLANILLA vuelve a como estaba antes de la corrida, con el " +
            "respaldo que guardó antes de escribir, y los PDFs ya generados se mueven a la carpeta de descartados.\n\n" +
            "¿Cancelar esta corrida?";
    }

    /// <summary>Resultado de la cancelación, con el lote a la vista y el play disponible otra vez.</summary>
    internal static string Cancelled(string batchCode) =>
        $"La corrida interrumpida del lote {batchCode} quedó cancelada por el analista: el lote se descarta y ya " +
        "puedes iniciar una corrida nueva.";

    /// <summary>La cancelación no se guardó: no se afirma que el lote quedó descartado.</summary>
    internal static string CancelFailed(string batchCode, string? detail)
    {
        string reason = string.IsNullOrWhiteSpace(detail)
            ? "la base local no respondió"
            : detail.Trim();

        return
            $"No se pudo cancelar la corrida interrumpida del lote {batchCode}: {reason}. El lote sigue marcado " +
            "como en ejecución.";
    }

    /// <summary>Dónde se detuvo la corrida, según lo que quedó guardado en las fases.</summary>
    private static string Stopped(InterruptedExecution interrupted)
    {
        if (interrupted.PhaseToClose is not int phase)
        {
            return "No se sabe en qué fase se detuvo.";
        }

        string name = ExecutionLabels.PhaseName(phase);

        return interrupted.PhaseWasRunning
            ? $"Se detuvo en la {name}."
            : $"No llegó a empezar la {name}.";
    }

    /// <summary>La frase va dentro de otra, así que su primera letra pasa a minúscula.</summary>
    private static string Lowered(string sentence) =>
        sentence.Length == 0 ? sentence : char.ToLowerInvariant(sentence[0]) + sentence[1..];
}
