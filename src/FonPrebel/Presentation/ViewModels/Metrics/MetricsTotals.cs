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
/// Los envíos separan los correos válidos de los destinatarios sin correo (S120) y los PDFs separan los
/// descartados de los pendientes. Cada línea de desglose cuenta un estado distinto, así las líneas del
/// lote suman el total y el desglose de envíos suma lo mismo que su número grande.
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

    /// <summary>Verdadero cuando se pudieron leer los destinatarios de todos los lotes del alcance.</summary>
    public bool RecipientsComplete => FailedBatchReads == 0;

    /// <summary>
    /// Cuenta lotes y destinatarios del alcance pedido. <paramref name="failedBatchReads"/> informa los
    /// lotes cuyos destinatarios no se pudieron leer, para que la pantalla no presente una suma parcial
    /// como si fuera el total.
    /// </summary>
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

            // S120: los correos pendientes de enviar son los que tienen correo válido y todavía no
            // salieron; sin correo usable (vacío o mal formado) va en su propia línea.
            if (!RecipientProcessingPolicy.IsDeliverableEmail(recipient.Email))
            {
                sendWithoutEmail++;
            }
            else
            {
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
                        sendPending++;
                        break;
                }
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
            failedBatchReads);
    }
}
