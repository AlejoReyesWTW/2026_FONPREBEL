using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Tests.Batches;
using FonPrebel.Tests.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.History;

/// <summary>
/// S85 (§2.31): la consulta de sólo lectura de la sección Historial. Trae todos los lotes guardados del más
/// reciente al más antiguo con su fecha visible, el estado, los conteos de correos y PDFs y las personas de
/// cada lote; consultar no modifica, no borra, no reanuda y no envía nada.
/// </summary>
public sealed class BatchHistoryQueryTests
{
    [Fact]
    public async Task Batches_come_newest_first_with_their_email_and_pdf_counts_and_people()
    {
        using BatchTestContext context = new();

        BatchCreated older = await context.CreateAsync(2026, 10);
        BatchCreated newer = await context.CreateAsync(2026, 11);

        await context.Recipients.RegisterAsync(
            older.BatchId,
            new[]
            {
                new RecipientRegistration("1000003", "Sin Correo", null),
                new RecipientRegistration("1000001", "Ana María Pérez", "ana@ejemplo.test"),
                new RecipientRegistration("1000002", "Luis Gómez", "luis@ejemplo.test"),
            });

        await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(older.BatchId, "1000001", PdfStatus.GENERADO));
        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(older.BatchId, "1000001", SendStatus.ENVIADO, ConfirmedAtUtc: DateTime.UtcNow));
        await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(older.BatchId, "1000002", PdfStatus.GENERADO));
        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(
                older.BatchId,
                "1000002",
                SendStatus.FALLIDO,
                ErrorMessage: "No se pudo agregar la copia (CC) en Outlook."));

        await context.RegisterAsync(newer.BatchId, "2000001");
        await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(newer.BatchId, "2000001", PdfStatus.GENERADO));

        IReadOnlyList<BatchHistoryEntry> entries = await context.History.ListBatchesAsync();

        Assert.Equal(2, entries.Count);
        Assert.Equal(newer.BatchId, entries[0].BatchId);
        Assert.Equal(older.BatchId, entries[1].BatchId);

        BatchHistoryEntry first = entries[1];

        Assert.Equal(older.Code, first.Code);
        Assert.Equal(BatchStatus.LISTO, first.Status);
        Assert.Equal(2026, first.PeriodYear);
        Assert.Equal(10, first.PeriodMonth);
        Assert.Equal(2, first.PdfGeneratedCount);
        Assert.Equal(3, first.TotalRecipientCount);
        Assert.Equal(new BatchEmailCounts(Sent: 1, Pending: 1, Sending: 0, Failed: 1, Uncertain: 0), first.Emails);

        Assert.Equal(new[] { "1000001", "1000002", "1000003" }, first.Recipients.Select(item => item.Cedula).ToArray());
        Assert.Equal("Ana María Pérez", first.Recipients[0].FullName);
        Assert.Equal("ana@ejemplo.test", first.Recipients[0].Email);
        Assert.Equal(PdfStatus.GENERADO, first.Recipients[0].PdfStatus);
        Assert.Equal(SendStatus.ENVIADO, first.Recipients[0].SendStatus);
        Assert.Equal(SendStatus.FALLIDO, first.Recipients[1].SendStatus);
        Assert.Equal("No se pudo agregar la copia (CC) en Outlook.", first.Recipients[1].LastErrorMessage);
        Assert.Null(first.Recipients[2].Email);

        BatchHistoryEntry second = entries[0];

        Assert.Equal(1, second.PdfGeneratedCount);
        Assert.Equal(1, second.TotalRecipientCount);
        Assert.Equal(new BatchEmailCounts(Sent: 0, Pending: 1, Sending: 0, Failed: 0, Uncertain: 0), second.Emails);
    }

    [Fact]
    public async Task Consulting_the_history_modifies_nothing()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync(2026, 11);

        await context.RegisterAsync(created.BatchId, "8123456");
        await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(created.BatchId, "8123456", PdfStatus.GENERADO));

        string before = await DescribeStoredStateAsync(context);

        IReadOnlyList<BatchHistoryEntry> entries = await context.History.ListBatchesAsync();

        Assert.Single(entries);
        Assert.Equal(before, await DescribeStoredStateAsync(context));
    }

    [Fact]
    public async Task The_date_is_the_last_execution_start_and_falls_back_to_the_creation()
    {
        using BatchTestContext context = new();
        BatchCreated resumed = await context.CreateAsync(2026, 11);

        DateTime createdOnly = new(2026, 3, 5, 8, 30, 0, DateTimeKind.Utc);
        DateTime firstStart = new(2026, 1, 10, 9, 0, 0, DateTimeKind.Utc);
        DateTime secondStart = new(2026, 1, 20, 14, 15, 0, DateTimeKind.Utc);
        DateTime bareCreated = new(2026, 2, 1, 7, 0, 0, DateTimeKind.Utc);

        using (AppDbContext db = context.Database.CreateContext())
        {
            Batch batch = await db.Batches.SingleAsync(item => item.Id == resumed.BatchId);
            batch.CreatedAtUtc = createdOnly;

            BatchExecution first = await db.BatchExecutions.SingleAsync(item => item.BatchId == resumed.BatchId);
            first.StartedAtUtc = firstStart;

            db.BatchExecutions.Add(new BatchExecution
            {
                BatchId = resumed.BatchId,
                Number = 2,
                Status = BatchStatus.EJECUTANDO,
                StartedAtUtc = secondStart,
            });

            db.Batches.Add(new Batch
            {
                Code = "MANUAL-2026-12",
                PeriodYear = 2026,
                PeriodMonth = 12,
                Status = BatchStatus.LISTO,
                CreatedAtUtc = bareCreated,
                CreatedBy = "analista",
            });

            await db.SaveChangesAsync();
        }

        IReadOnlyList<BatchHistoryEntry> entries = await context.History.ListBatchesAsync();

        Assert.Equal(2, entries.Count);

        BatchHistoryEntry resumedEntry = entries.Single(entry => entry.BatchId == resumed.BatchId);
        BatchHistoryEntry bareEntry = entries.Single(entry => entry.Code == "MANUAL-2026-12");

        Assert.Equal(secondStart, resumedEntry.DateUtc);
        Assert.Equal(bareCreated, bareEntry.DateUtc);
    }

    [Fact]
    public async Task Batches_are_listed_by_their_most_recent_date_first()
    {
        using BatchTestContext context = new();
        BatchCreated resumedBatch = await context.CreateAsync(2026, 10);
        BatchCreated plainBatch = await context.CreateAsync(2026, 11);

        using (AppDbContext db = context.Database.CreateContext())
        {
            Batch resumed = await db.Batches.SingleAsync(item => item.Id == resumedBatch.BatchId);
            resumed.CreatedAtUtc = new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc);

            BatchExecution resumedExecution = await db.BatchExecutions
                .SingleAsync(item => item.BatchId == resumedBatch.BatchId);
            resumedExecution.StartedAtUtc = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);

            Batch plain = await db.Batches.SingleAsync(item => item.Id == plainBatch.BatchId);
            plain.CreatedAtUtc = new DateTime(2026, 5, 5, 8, 0, 0, DateTimeKind.Utc);

            BatchExecution plainExecution = await db.BatchExecutions
                .SingleAsync(item => item.BatchId == plainBatch.BatchId);
            plainExecution.StartedAtUtc = new DateTime(2026, 5, 5, 8, 0, 0, DateTimeKind.Utc);

            await db.SaveChangesAsync();
        }

        IReadOnlyList<BatchHistoryEntry> entries = await context.History.ListBatchesAsync();

        Assert.Equal(
            new[] { resumedBatch.BatchId, plainBatch.BatchId },
            entries.Select(entry => entry.BatchId).ToArray());
    }

    [Fact]
    public async Task Without_batches_the_query_returns_an_empty_list()
    {
        using BatchTestContext context = new();

        IReadOnlyList<BatchHistoryEntry> entries = await context.History.ListBatchesAsync();

        Assert.Empty(entries);
    }

    [Fact]
    public async Task Without_an_accessible_database_the_query_returns_no_batches_instead_of_failing()
    {
        BatchHistoryQuery query = new(new ThrowingContextFactory(), NullLogger<BatchHistoryQuery>.Instance);

        IReadOnlyList<BatchHistoryEntry> entries = await query.ListBatchesAsync();

        Assert.Empty(entries);
    }

    private static async Task<string> DescribeStoredStateAsync(BatchTestContext context)
    {
        using AppDbContext db = context.Database.CreateContext();

        Batch batch = await db.Batches.AsNoTracking().SingleAsync();
        BatchExecution execution = await db.BatchExecutions.AsNoTracking().SingleAsync();
        BatchRecipient recipient = await db.BatchRecipients.AsNoTracking().SingleAsync();

        return string.Join(
            "|",
            batch.Code,
            batch.Status,
            batch.CreatedAtUtc.ToString("O"),
            batch.PeriodYear,
            batch.PeriodMonth,
            execution.Status,
            execution.StartedAtUtc.ToString("O"),
            recipient.Cedula,
            recipient.PdfStatus,
            recipient.SendStatus,
            recipient.UpdatedAtUtc.ToString("O"));
    }
}
