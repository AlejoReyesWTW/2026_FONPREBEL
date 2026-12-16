using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Infrastructure.Database;

/// <summary>
/// Consulta de sólo lectura de la sección Historial (§2.31, S85). Cada lectura abre su propio contexto desde
/// la factoría, sin rastrear cambios: devuelve instantáneas y no modifica, no borra, no reanuda ni envía nada.
/// </summary>
public sealed class BatchHistoryQuery : IBatchHistoryQuery
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ILogger<BatchHistoryQuery> _logger;

    public BatchHistoryQuery(IDbContextFactory<AppDbContext> contextFactory, ILogger<BatchHistoryQuery> logger)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _contextFactory = contextFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<BatchHistoryEntry>> ListBatchesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using AppDbContext context = await _contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);

            // Lotes, ejecuciones y personas se leen de una vez y sin rastreo: la sección es de sólo lectura.
            List<Batch> batches = await context.Batches
                .AsNoTracking()
                .AsSplitQuery()
                .Include(batch => batch.Executions)
                .Include(batch => batch.Recipients)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return batches
                .Select(ToEntry)
                .OrderByDescending(entry => entry.DateUtc)
                .ThenByDescending(entry => entry.BatchId)
                .ToArray();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStorageFailure(exception, "leer el historial de lotes");

            return Array.Empty<BatchHistoryEntry>();
        }
    }

    private static BatchHistoryEntry ToEntry(Batch batch)
    {
        // La fecha visible es la de la última ejecución —la de mayor número—; sin ejecuciones, la creación.
        DateTime date = batch.Executions
            .OrderByDescending(execution => execution.Number)
            .ThenByDescending(execution => execution.Id)
            .Select(execution => (DateTime?)execution.StartedAtUtc)
            .FirstOrDefault() ?? batch.CreatedAtUtc;

        int sent = 0;
        int pending = 0;
        int sending = 0;
        int failed = 0;
        int uncertain = 0;
        int pdfGenerated = 0;

        foreach (BatchRecipient recipient in batch.Recipients)
        {
            switch (recipient.SendStatus)
            {
                case SendStatus.ENVIANDO:
                    sending++;
                    break;
                case SendStatus.ENVIADO:
                    sent++;
                    break;
                case SendStatus.FALLIDO:
                    failed++;
                    break;
                case SendStatus.INCIERTO:
                    uncertain++;
                    break;
                default:
                    pending++;
                    break;
            }

            if (recipient.PdfStatus == PdfStatus.GENERADO)
            {
                pdfGenerated++;
            }
        }

        BatchHistoryRecipient[] recipients = batch.Recipients
            .OrderBy(recipient => recipient.Cedula, StringComparer.Ordinal)
            .Select(recipient => new BatchHistoryRecipient(
                recipient.Cedula,
                recipient.FullName,
                recipient.Email,
                recipient.PdfStatus,
                recipient.SendStatus,
                recipient.LastErrorMessage))
            .ToArray();

        return new BatchHistoryEntry(
            batch.Id,
            batch.Code,
            date,
            batch.Status,
            batch.PeriodYear,
            batch.PeriodMonth,
            pdfGenerated,
            batch.Recipients.Count,
            new BatchEmailCounts(sent, pending, sending, failed, uncertain),
            recipients);
    }

    private void LogStorageFailure(Exception exception, string action) =>
        _logger.LogError(
            exception,
            "No se pudo {Action}: la base local no está accesible o no está migrada.",
            action);
}
