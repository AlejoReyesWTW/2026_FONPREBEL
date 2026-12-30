using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Infrastructure.Database;

/// <summary>
/// Consulta de sólo lectura de la sección Historial (§2.31, S85 y S105). Cada lectura abre su propio contexto
/// desde la factoría, sin rastrear cambios: devuelve instantáneas y no modifica, no borra, no reanuda ni envía
/// nada. La página y la búsqueda se resuelven en la base con <c>Skip</c>/<c>Take</c> y conteo total.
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

    /// <inheritdoc />
    public async Task<BatchHistoryPage> QueryPageAsync(
        int page,
        string? searchText = null,
        CancellationToken cancellationToken = default)
    {
        int requestedPage = page < 1 ? 1 : page;
        const int pageSize = BatchHistoryPage.DefaultPageSize;

        try
        {
            await using AppDbContext context = await _contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);

            IQueryable<Batch> query = context.Batches.AsNoTracking();
            string needle = searchText?.Trim() ?? string.Empty;

            if (needle.Length > 0)
            {
                string pattern = $"%{EscapeLike(needle)}%";
                query = query.Where(batch =>
                    EF.Functions.Like(batch.Code, pattern, "\\")
                    || batch.Recipients.Any(recipient =>
                        recipient.Email != null && EF.Functions.Like(recipient.Email, pattern, "\\")));
            }

            int totalCount = await query.CountAsync(cancellationToken).ConfigureAwait(false);
            int totalPages = totalCount == 0 ? 0 : (totalCount + pageSize - 1) / pageSize;
            int effectivePage = totalPages == 0 ? 1 : Math.Min(requestedPage, totalPages);

            // S140: la página se arma en la base con los agregados calculados en SQL y sin traer las personas
            // de cada lote; las personas se piden aparte cuando el analista abre la fila.
            var rows = await OrderNewestFirst(query)
                .Skip((effectivePage - 1) * pageSize)
                .Take(pageSize)
                .Select(batch => new
                {
                    BatchId = batch.Id,
                    batch.Code,
                    batch.CreatedAtUtc,
                    LastStartedAtUtc = batch.Executions
                        .OrderByDescending(execution => execution.Number)
                        .ThenByDescending(execution => execution.Id)
                        .Select(execution => (DateTime?)execution.StartedAtUtc)
                        .FirstOrDefault(),
                    LastFinishedAtUtc = batch.Executions
                        .OrderByDescending(execution => execution.Number)
                        .ThenByDescending(execution => execution.Id)
                        .Select(execution => execution.FinishedAtUtc)
                        .FirstOrDefault(),
                    batch.Status,
                    batch.PeriodYear,
                    batch.PeriodMonth,
                    PdfGeneratedCount = batch.Recipients
                        .Count(recipient => recipient.PdfStatus == PdfStatus.GENERADO),
                    TotalRecipientCount = batch.Recipients.Count(),
                    Sent = batch.Recipients.Count(recipient => recipient.SendStatus == SendStatus.ENVIADO),
                    Pending = batch.Recipients.Count(recipient =>
                        recipient.SendStatus != SendStatus.ENVIANDO
                        && recipient.SendStatus != SendStatus.ENVIADO
                        && recipient.SendStatus != SendStatus.FALLIDO
                        && recipient.SendStatus != SendStatus.INCIERTO),
                    Sending = batch.Recipients.Count(recipient => recipient.SendStatus == SendStatus.ENVIANDO),
                    Failed = batch.Recipients.Count(recipient => recipient.SendStatus == SendStatus.FALLIDO),
                    Uncertain = batch.Recipients.Count(recipient => recipient.SendStatus == SendStatus.INCIERTO),
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            BatchHistoryEntry[] entries = rows
                .Select(row => new BatchHistoryEntry(
                    row.BatchId,
                    row.Code,
                    row.LastStartedAtUtc ?? row.CreatedAtUtc,
                    row.Status,
                    row.PeriodYear,
                    row.PeriodMonth,
                    row.PdfGeneratedCount,
                    row.TotalRecipientCount,
                    new BatchEmailCounts(
                        row.Sent,
                        row.Pending,
                        row.Sending,
                        row.Failed,
                        row.Uncertain),
                    Array.Empty<BatchHistoryRecipient>(),
                    ElapsedTimeText.Between(row.LastStartedAtUtc, row.LastFinishedAtUtc)))
                .OrderByDescending(entry => entry.DateUtc)
                .ThenByDescending(entry => entry.BatchId)
                .ToArray();

            return new BatchHistoryPage(entries, effectivePage, totalCount, pageSize);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStorageFailure(exception, "consultar la página del historial de lotes");

            return new BatchHistoryPage(Array.Empty<BatchHistoryEntry>(), requestedPage, 0, pageSize);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<BatchHistoryRecipient>> QueryRecipientsAsync(
        int batchId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using AppDbContext context = await _contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);

            List<BatchRecipient> recipients = await context.BatchRecipients
                .AsNoTracking()
                .Where(recipient => recipient.BatchId == batchId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return recipients
                .OrderBy(recipient => recipient.Cedula, StringComparer.Ordinal)
                .Select(ToRecipient)
                .ToArray();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStorageFailure(exception, "leer las personas de un lote del historial");

            return Array.Empty<BatchHistoryRecipient>();
        }
    }

    /// <summary>Orden estable en la base: la fecha visible más reciente y, a igualdad, el lote más nuevo.</summary>
    private static IQueryable<Batch> OrderNewestFirst(IQueryable<Batch> query) =>
        query
            .OrderByDescending(batch => batch.Executions
                .OrderByDescending(execution => execution.Number)
                .ThenByDescending(execution => execution.Id)
                .Select(execution => (DateTime?)execution.StartedAtUtc)
                .FirstOrDefault() ?? batch.CreatedAtUtc)
            .ThenByDescending(batch => batch.Id);

    private static string EscapeLike(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private static BatchHistoryEntry ToEntry(Batch batch)
    {
        // La fecha visible es la de la última ejecución —la de mayor número—; sin ejecuciones, la creación.
        BatchExecution? last = batch.Executions
            .OrderByDescending(execution => execution.Number)
            .ThenByDescending(execution => execution.Id)
            .FirstOrDefault();
        DateTime date = last?.StartedAtUtc ?? batch.CreatedAtUtc;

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
            .Select(ToRecipient)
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
            recipients,
            ElapsedTimeText.Between(last?.StartedAtUtc, last?.FinishedAtUtc));
    }

    private static BatchHistoryRecipient ToRecipient(BatchRecipient recipient) =>
        new(
            recipient.Cedula,
            recipient.FullName,
            recipient.Email,
            recipient.PdfStatus,
            recipient.SendStatus,
            recipient.LastErrorMessage,
            recipient.LastSendStartedAtUtc,
            recipient.LastSendDurationMs);

    private void LogStorageFailure(Exception exception, string action) =>
        _logger.LogError(
            exception,
            "No se pudo {Action}: la base local no está accesible o no está migrada.",
            action);
}
