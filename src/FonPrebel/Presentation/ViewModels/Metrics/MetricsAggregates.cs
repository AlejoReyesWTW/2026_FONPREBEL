using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Presentation.ViewModels.Metrics;

/// <summary>
/// Agregados de S129 (spec 0.45) para el tablero de Métricas: en qué grupo termina cada lote, cómo se agrupan
/// los fallos por su causa y cuánto tardó en promedio cada fase. Se calculan desde los registros persistidos de
/// SQLite, nunca desde contadores propios en memoria.
/// </summary>
/// <remarks>
/// Los cuatro grupos son los del §2.22: éxito total, éxito parcial, fracaso y detenido o descartado por el
/// analista. Un lote que sigue en curso no entra en el porcentaje de éxito. Ningún fallo se pierde: lo que no
/// cae en una categoría de la taxonomía se cuenta como «otros».
/// </remarks>
internal static class MetricsAggregates
{
    /// <summary>
    /// S129 (spec 0.45): grupo en que terminó el lote. Éxito total es el lote completado sin faltantes —todos los
    /// PDFs posibles generados y todos los correos enviables enviados, con los destinatarios sin correo fuera de
    /// la cuenta, que no son un fallo—; éxito parcial, el lote completado con algún PDF sin generar o algún correo
    /// enviable que no salió, aunque alguna fase haya quedado <c>FALLIDA</c>; fracaso, el proceso que no se
    /// completó ni está a medias de una reanudación; y detenido o descartado, lo que cerró el analista.
    /// </summary>
    public static BatchOutcomeGroup Classify(BatchSummary batch, IReadOnlyList<BatchRecipient> recipients)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(recipients);

        switch (batch.Status)
        {
            case BatchStatus.TERMINADO_POR_ANALISTA:
            case BatchStatus.CANCELADO_POR_ANALISTA:
                return BatchOutcomeGroup.AnalystStopped;
            case BatchStatus.PAUSADO_POR_INCONSISTENCIA:
            case BatchStatus.VALIDANDO_RECUPERACION:
            case BatchStatus.CANCELADO:
                return BatchOutcomeGroup.Failed;
            case BatchStatus.LISTO:
            case BatchStatus.LISTO_PARA_REANUDAR:
            case BatchStatus.EJECUTANDO:
                return BatchOutcomeGroup.InProgress;
        }

        // Un lote COMPLETADO nunca es fracaso: si una fase quedó FALLIDA (por ejemplo la Fase 3 por PDF_INCOMPLETO)
        // pero la corrida terminó, lo que faltó es un éxito parcial. Sólo la fase FALLIDA cuenta en «Fallos por causa».
        bool missingPdf = recipients.Any(recipient => recipient.PdfStatus is PdfStatus.PENDIENTE or PdfStatus.FALLIDO);
        bool unsentMail = recipients.Any(recipient =>
            RecipientProcessingPolicy.IsDeliverableEmail(recipient.Email)
                && recipient.SendStatus != SendStatus.ENVIADO);

        return missingPdf || unsentMail ? BatchOutcomeGroup.SuccessPartial : BatchOutcomeGroup.SuccessTotal;
    }

    /// <summary>
    /// S129: causa de un fallo según el motivo y el código que ya quedaron registrados. Un motivo que no cae en
    /// ninguna de las categorías de la especificación se cuenta como «otros»: nunca se pierde.
    /// </summary>
    public static FailureCause ClassifyCause(string? code, string? message)
    {
        string errorCode = code ?? string.Empty;
        string reason = message ?? string.Empty;

        if (Matches(errorCode, "SIN_CORREO")
            || Matches(reason, "sin correo", "no tiene correo", "falta de correo", "correo no válido", "correo no valido"))
        {
            return FailureCause.MissingEmail;
        }

        if (Matches(errorCode, "SIN_PDF", "PDF_INCOMPLETO")
            || Matches(reason, "ruta del pdf", "no se pudo generar el pdf", "sin pdf", "no está generado", "faltan pdf", "falta de pdf", "pdf incompleto"))
        {
            return FailureCause.MissingPdf;
        }

        if (Matches(reason, "adjuntar el pdf", "no se pudo adjuntar"))
        {
            return FailureCause.PdfAttachment;
        }

        if (Matches(reason, "confirmar el destinatario", "destinatario en outlook"))
        {
            return FailureCause.RecipientConfirmation;
        }

        if (Matches(reason, "escribir el asunto", "asunto en outlook"))
        {
            return FailureCause.Subject;
        }

        if (Matches(reason, "pulsar el bot", "«enviar»", "no confirmó el envío tras varios intentos", "no confirmo el envio tras varios intentos"))
        {
            return FailureCause.SendButton;
        }

        if (Matches(errorCode, "SESION") || Matches(reason, "sesión", "sesion"))
        {
            return FailureCause.MailSession;
        }

        return FailureCause.Other;
    }

    /// <summary>
    /// S129: cuenta los lotes del alcance en cada uno de los cuatro grupos. Cada lote cerrado cae en un solo
    /// grupo y los que siguen en curso no suman en el porcentaje de éxito.
    /// </summary>
    public static OutcomeCounts CountOutcomes(
        IReadOnlyList<BatchSummary> batches,
        IReadOnlyList<BatchRecipient> recipients)
    {
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(recipients);

        ILookup<int, BatchRecipient> byBatch = recipients.ToLookup(recipient => recipient.BatchId);
        int successTotal = 0;
        int successPartial = 0;
        int failed = 0;
        int analystStopped = 0;

        foreach (BatchSummary batch in batches)
        {
            switch (Classify(batch, byBatch[batch.BatchId].ToArray()))
            {
                case BatchOutcomeGroup.SuccessTotal:
                    successTotal++;
                    break;
                case BatchOutcomeGroup.SuccessPartial:
                    successPartial++;
                    break;
                case BatchOutcomeGroup.Failed:
                    failed++;
                    break;
                case BatchOutcomeGroup.AnalystStopped:
                    analystStopped++;
                    break;
            }
        }

        return new OutcomeCounts(successTotal, successPartial, failed, analystStopped);
    }

    /// <summary>
    /// S129: cuenta los fallos de envío y de fase una sola vez cada uno. El destinatario al que no se le pudo
    /// escribir cae por el motivo de su último error; el que no tiene correo suma en «falta de correo» y el que
    /// tiene correo válido sin PDF generado suma en «falta de PDF».
    /// </summary>
    public static IReadOnlyList<FailureCauseCount> FailureCauses(
        IReadOnlyList<BatchSummary> batches,
        IReadOnlyList<BatchRecipient> recipients)
    {
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(recipients);

        Dictionary<FailureCause, int> counts = Enum
            .GetValues<FailureCause>()
            .ToDictionary(cause => cause, _ => 0);

        foreach (BatchRecipient recipient in recipients)
        {
            if (recipient.SendStatus is SendStatus.FALLIDO or SendStatus.INCIERTO)
            {
                counts[ClassifyCause(recipient.LastErrorCode, recipient.LastErrorMessage)]++;
                continue;
            }

            if (recipient.SendStatus == SendStatus.ENVIADO)
            {
                continue;
            }

            if (!RecipientProcessingPolicy.IsDeliverableEmail(recipient.Email))
            {
                counts[FailureCause.MissingEmail]++;
            }
            else if (recipient.PdfStatus is PdfStatus.PENDIENTE or PdfStatus.FALLIDO)
            {
                counts[FailureCause.MissingPdf]++;
            }
        }

        foreach (PhaseSnapshot phase in batches.SelectMany(batch => batch.PhaseHistory))
        {
            if (phase.Status == PhaseStatus.FALLIDA)
            {
                counts[ClassifyCause(phase.LastErrorCode, phase.LastErrorMessage)]++;
            }
        }

        return counts.Select(pair => new FailureCauseCount(pair.Key, pair.Value)).ToArray();
    }

    /// <summary>
    /// S129: promedio de cada fase con sus horas de inicio y fin, y cuántas corridas la ejecutaron. Una fase que
    /// ninguna corrida ejecutó no se inventa: no aparece.
    /// </summary>
    public static IReadOnlyList<PhaseAverage> PhaseAverages(IReadOnlyList<BatchSummary> batches)
    {
        ArgumentNullException.ThrowIfNull(batches);

        List<PhaseAverage> averages = new();

        IEnumerable<PhaseSnapshot> recorded = batches
            .SelectMany(batch => batch.PhaseHistory)
            .Where(phase => phase.HasDuration);

        foreach (IGrouping<int, PhaseSnapshot> group in recorded.GroupBy(phase => phase.Phase).OrderBy(group => group.Key))
        {
            double ticks = group.Average(phase => phase.Duration!.Value.Ticks);

            averages.Add(new PhaseAverage(
                group.Key,
                TimeSpan.FromTicks((long)Math.Round(ticks, MidpointRounding.AwayFromZero)),
                group.Count()));
        }

        return averages;
    }

    private static bool Matches(string text, params string[] needles) =>
        needles.Any(needle => text.Contains(needle, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Cuántos lotes del alcance terminaron en cada grupo (S129).</summary>
public sealed record OutcomeCounts(int SuccessTotal, int SuccessPartial, int Failed, int AnalystStopped);

/// <summary>Grupo en que termina un lote para el indicador «Éxito de los procesos» (S129, spec 0.45).</summary>
public enum BatchOutcomeGroup
{
    /// <summary>Todavía no se cerró: no entra en el porcentaje de éxito.</summary>
    InProgress,

    /// <summary>Se generaron todos los PDFs posibles y se enviaron todos los correos que correspondían.</summary>
    SuccessTotal,

    /// <summary>El lote terminó, pero faltó un PDF o un correo con correo válido que no salió.</summary>
    SuccessPartial,

    /// <summary>La corrida falló en alguna fase o el lote no llegó a procesarse.</summary>
    Failed,

    /// <summary>El analista lo detuvo o lo descartó: no es un éxito ni un fracaso.</summary>
    AnalystStopped,
}

/// <summary>Causas de fallo que agrupa el indicador «Fallos por causa» (S129, §2.22).</summary>
public enum FailureCause
{
    /// <summary>Falta de correo.</summary>
    MissingEmail,

    /// <summary>Falta de PDF.</summary>
    MissingPdf,

    /// <summary>Adjunto del PDF.</summary>
    PdfAttachment,

    /// <summary>Confirmación del destinatario.</summary>
    RecipientConfirmation,

    /// <summary>Escritura del asunto.</summary>
    Subject,

    /// <summary>Pulsación de «Enviar».</summary>
    SendButton,

    /// <summary>Sesión de correo caída.</summary>
    MailSession,

    /// <summary>Cualquier otro motivo: nunca se pierde un fallo.</summary>
    Other,
}

/// <summary>Cuántos fallos registrados hay en una causa.</summary>
public sealed record FailureCauseCount(FailureCause Cause, int Count);

/// <summary>Promedio de una fase y en cuántas corridas se ejecutó (S129).</summary>
public sealed record PhaseAverage(int Phase, TimeSpan Average, int RunCount);
