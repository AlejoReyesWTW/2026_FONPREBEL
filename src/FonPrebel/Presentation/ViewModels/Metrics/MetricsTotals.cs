using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Presentation.ViewModels.Metrics;

/// <summary>
/// Contadores del tablero de Métricas, calculados desde los registros persistidos en SQLite (§2.22):
/// nunca desde contadores propios en memoria.
/// </summary>
/// <remarks>
/// Los estados salen de las entidades reales: el lote y su ejecución de <see cref="BatchSummary"/>, el
/// PDF de <see cref="BatchRecipient.PdfStatus"/> y el envío de <see cref="BatchRecipient.SendStatus"/>.
/// Los envíos reparten los destinatarios por su estado real de envío y apartan en su propia línea a los que no
/// tienen correo válido, así no se repite ni se pierde ninguno; los PDFs separan los descartados de los
/// pendientes. S126 (spec 0.44): las líneas del lote suman el total de lotes y el desglose de envíos suma lo mismo
/// que su número grande, que es el total de destinatarios considerados en el envío.
/// </remarks>
public sealed record MetricsTotals(
    int BatchCount,
    int CompletedBatchCount,
    int RunningBatchCount,
    int InterruptedBatchCount,
    int ReadyBatchCount,
    int CancelledBatchCount,
    int TerminatedBatchCount,
    int ExecutionCount,
    int RecipientCount,
    int RecipientsWithEmail,
    int RecipientsWithoutEmail,
    int SendPending,
    int SendSending,
    int SendSent,
    int SendFailed,
    int SendUncertain,
    int SendWithoutEmail,
    int PdfGenerated,
    int PdfPending,
    int PdfFailed,
    int PdfDiscarded,
    int FailedBatchReads)
{
    /// <summary>Todos los contadores en cero: lo que se muestra antes de la primera lectura.</summary>
    public static MetricsTotals Empty { get; } =
        new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    // S129 (spec 0.45): lotes cerrados por cómo terminaron —éxito total, éxito parcial, fracaso y los detenidos o
    // descartados por el analista—. El porcentaje de éxito es el éxito total sobre los lotes cerrados; los lotes
    // que siguen en curso no entran.
    public int SuccessTotalBatchCount { get; init; }
    public int SuccessPartialBatchCount { get; init; }
    public int FailedBatchCount { get; init; }
    public int AnalystStoppedBatchCount { get; init; }
    public int ClosedBatchCount =>
        SuccessTotalBatchCount + SuccessPartialBatchCount + FailedBatchCount + AnalystStoppedBatchCount;

    // Fallos registrados por causa, en el orden de la taxonomía del §2.22, y su total.
    public IReadOnlyList<FailureCauseCount> FailureCauses { get; init; } = Array.Empty<FailureCauseCount>();
    public int FailureCount => FailureCauses.Sum(cause => cause.Count);

    // Tiempo medio de cada fase que alguna corrida ejecutó, con cuántas corridas la ejecutaron.
    public IReadOnlyList<PhaseAverage> PhaseAverages { get; init; } = Array.Empty<PhaseAverage>();

    /// <summary>Verdadero cuando se pudieron leer los destinatarios de todos los lotes del alcance.</summary>
    public bool RecipientsComplete => FailedBatchReads == 0;

    /// <summary>
    /// Cuenta lotes y destinatarios del alcance pedido. <paramref name="failedBatchReads"/> informa los
    /// lotes cuyos destinatarios no se pudieron leer, para que la pantalla no presente una suma parcial
    /// como si fuera el total.
    /// </summary>
    /// <remarks>
    /// S126 (R3-003): los envíos se reparten primero por su estado real —un destinatario ya enviado cuenta como
    /// enviado aunque su correo no tenga formato válido— y los pendientes sin correo válido van en la línea
    /// «sin correo». <see cref="SendPending"/> son los correos pendientes de enviar: con correo válido y todavía
    /// sin salir, y son la suma accionable del desglose, no su número grande.
    /// </remarks>
    public static MetricsTotals From(
        IReadOnlyList<BatchSummary> batches,
        IReadOnlyList<BatchRecipient> recipients,
        int failedBatchReads)
    {
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(recipients);

        int completedBatches = 0;
        int runningBatches = 0;
        int interruptedBatches = 0;
        int readyBatches = 0;
        int cancelledBatches = 0;
        int terminatedBatches = 0;
        int executions = 0;

        foreach (BatchSummary batch in batches)
        {
            executions += batch.ExecutionCount;

            switch (batch.Status)
            {
                case BatchStatus.COMPLETADO:
                    completedBatches++;
                    break;
                case BatchStatus.EJECUTANDO:
                    runningBatches++;
                    break;
                case BatchStatus.PAUSADO_POR_INCONSISTENCIA:
                case BatchStatus.VALIDANDO_RECUPERACION:
                    interruptedBatches++;
                    break;
                case BatchStatus.LISTO:
                case BatchStatus.LISTO_PARA_REANUDAR:
                    readyBatches++;
                    break;
                case BatchStatus.CANCELADO:
                case BatchStatus.CANCELADO_POR_ANALISTA:
                    cancelledBatches++;
                    break;
                case BatchStatus.TERMINADO_POR_ANALISTA:
                    terminatedBatches++;
                    break;
            }
        }

        int withEmail = 0;
        int sendPending = 0;
        int sendSending = 0;
        int sendSent = 0;
        int sendFailed = 0;
        int sendUncertain = 0;
        int sendWithoutEmail = 0;
        int pdfGenerated = 0;
        int pdfPending = 0;
        int pdfFailed = 0;
        int pdfDiscarded = 0;

        foreach (BatchRecipient recipient in recipients)
        {
            if (!string.IsNullOrWhiteSpace(recipient.Email))
            {
                withEmail++;
            }

            // S126 (spec 0.44): manda el estado real de envío; los pendientes se separan entre los que tienen
            // correo válido y los que no, así nadie se repite y nadie se pierde en el desglose.
            switch (recipient.SendStatus)
            {
                case SendStatus.ENVIANDO:
                    sendSending++;
                    break;
                case SendStatus.ENVIADO:
                    sendSent++;
                    break;
                case SendStatus.FALLIDO:
                    sendFailed++;
                    break;
                case SendStatus.INCIERTO:
                    sendUncertain++;
                    break;
                default:
                    if (RecipientProcessingPolicy.IsDeliverableEmail(recipient.Email))
                    {
                        sendPending++;
                    }
                    else
                    {
                        sendWithoutEmail++;
                    }

                    break;
            }

            switch (recipient.PdfStatus)
            {
                case PdfStatus.GENERADO:
                    pdfGenerated++;
                    break;
                case PdfStatus.FALLIDO:
                    pdfFailed++;
                    break;
                case PdfStatus.DESCARTADO:
                    pdfDiscarded++;
                    break;
                default:
                    pdfPending++;
                    break;
            }
        }

        // S129: los agregados de éxito por lote, fallos por causa y tiempo medio por fase viven en
        // MetricsAggregates; acá sólo se guardan en sus contadores.
        OutcomeCounts outcomes = MetricsAggregates.CountOutcomes(batches, recipients);

        return new MetricsTotals(
            batches.Count,
            completedBatches,
            runningBatches,
            interruptedBatches,
            readyBatches,
            cancelledBatches,
            terminatedBatches,
            executions,
            recipients.Count,
            withEmail,
            recipients.Count - withEmail,
            sendPending,
            sendSending,
            sendSent,
            sendFailed,
            sendUncertain,
            sendWithoutEmail,
            pdfGenerated,
            pdfPending,
            pdfFailed,
            pdfDiscarded,
            failedBatchReads)
        {
            SuccessTotalBatchCount = outcomes.SuccessTotal,
            SuccessPartialBatchCount = outcomes.SuccessPartial,
            FailedBatchCount = outcomes.Failed,
            AnalystStoppedBatchCount = outcomes.AnalystStopped,
            FailureCauses = MetricsAggregates.FailureCauses(batches, recipients),
            PhaseAverages = MetricsAggregates.PhaseAverages(batches),
        };
    }
}
