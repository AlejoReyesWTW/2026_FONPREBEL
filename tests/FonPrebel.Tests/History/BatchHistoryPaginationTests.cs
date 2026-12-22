using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Tests.Batches;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.History;

/// <summary>
/// S105 (T53): la consulta paginada del Historial. Una página de 10 lotes, conteo total y búsqueda en la
/// base por código de lote o por el correo de alguna persona, sin cargar todos los lotes ni todas las personas.
/// </summary>
public sealed class BatchHistoryPaginationTests
{
    [Fact]
    public async Task A_page_returns_ten_batches_newest_first_with_the_total_count()
    {
        using BatchTestContext context = new();
        List<BatchCreated> created = await CreateOrderedBatchesAsync(context, 25);

        BatchHistoryPage first = await context.History.QueryPageAsync(1);
        BatchHistoryPage second = await context.History.QueryPageAsync(2);
        BatchHistoryPage third = await context.History.QueryPageAsync(3);

        Assert.Equal(25, first.TotalCount);
        Assert.Equal(10, first.PageSize);
        Assert.Equal(1, first.Page);
        Assert.Equal(3, first.TotalPages);
        Assert.Equal(10, first.Entries.Count);
        Assert.Equal(
            Enumerable.Range(16, 10).Reverse().Select(index => created[index - 1].BatchId),
            first.Entries.Select(entry => entry.BatchId));

        Assert.Equal(2, second.Page);
        Assert.Equal(10, second.Entries.Count);
        Assert.Equal(
            Enumerable.Range(6, 10).Reverse().Select(index => created[index - 1].BatchId),
            second.Entries.Select(entry => entry.BatchId));

        Assert.Equal(3, third.Page);
        Assert.Equal(5, third.Entries.Count);
        Assert.Equal(
            Enumerable.Range(1, 5).Reverse().Select(index => created[index - 1].BatchId),
            third.Entries.Select(entry => entry.BatchId));
    }

    [Fact]
    public async Task The_page_carries_no_people_and_each_batch_loads_only_its_own()
    {
        using BatchTestContext context = new();
        List<BatchCreated> created = await CreateOrderedBatchesAsync(context, 12);

        for (int index = 0; index < created.Count; index++)
        {
            string cedula = $"100{index:00}";
            await context.RegisterAsync(created[index].BatchId, cedula, email: $"{cedula}@ejemplo.test");
        }

        BatchHistoryPage page = await context.History.QueryPageAsync(2);

        Assert.Equal(2, page.Entries.Count);
        Assert.Equal(new[] { created[1].BatchId, created[0].BatchId }, page.Entries.Select(entry => entry.BatchId));
        Assert.All(page.Entries, entry => Assert.Empty(entry.Recipients));

        foreach (BatchHistoryEntry entry in page.Entries)
        {
            BatchHistoryRecipient person = Assert.Single(await context.History.QueryRecipientsAsync(entry.BatchId));
            string expectedCedula = entry.BatchId == created[1].BatchId ? "10001" : "10000";

            Assert.Equal(expectedCedula, person.Cedula);
        }
    }

    [Fact]
    public async Task Search_filters_in_the_database_by_batch_code_or_recipient_email_ignoring_case()
    {
        using BatchTestContext context = new();
        BatchCreated first = await context.CreateAsync(2026, 10);
        BatchCreated second = await context.CreateAsync(2026, 11);

        await context.RegisterAsync(first.BatchId, "1001", email: "Carlos@Otro.test");
        await context.RegisterAsync(second.BatchId, "1002", email: "ana@EJEMPLO.test");

        // S143: el código del lote es LOT-NNN; la búsqueda lo encuentra sin distinguir mayúsculas.
        BatchHistoryPage byCode = await context.History.QueryPageAsync(1, "lot-001");
        BatchHistoryPage byEmail = await context.History.QueryPageAsync(1, "ANA@ejemplo");
        BatchHistoryPage byCodeNoMatch = await context.History.QueryPageAsync(1, "no-existe");

        Assert.Equal(new[] { first.BatchId }, byCode.Entries.Select(entry => entry.BatchId));
        Assert.Equal(1, byCode.TotalCount);
        Assert.Equal(new[] { second.BatchId }, byEmail.Entries.Select(entry => entry.BatchId));
        Assert.Equal(1, byEmail.TotalCount);
        Assert.Empty(byCodeNoMatch.Entries);
        Assert.Equal(0, byCodeNoMatch.TotalCount);
        Assert.Equal(1, byCodeNoMatch.Page);
    }

    [Fact]
    public async Task Search_escapes_like_wildcards_so_percent_and_underscore_match_literally()
    {
        using BatchTestContext context = new();
        await AddManualBatchAsync(context, "LOTE_%_LITERAL", 2026, 11, new DateTime(2026, 11, 3, 8, 0, 0, DateTimeKind.Utc));
        await AddManualBatchAsync(context, "2026-11-001", 2026, 11, new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc));
        await AddManualBatchAsync(context, "2026-11-002", 2026, 11, new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc));

        BatchHistoryPage percent = await context.History.QueryPageAsync(1, "%");
        BatchHistoryPage underscore = await context.History.QueryPageAsync(1, "_");

        Assert.Equal(new[] { "LOTE_%_LITERAL" }, percent.Entries.Select(entry => entry.Code));
        Assert.Equal(new[] { "LOTE_%_LITERAL" }, underscore.Entries.Select(entry => entry.Code));
    }

    [Fact]
    public async Task Search_paginates_the_matching_batches_with_the_total_of_the_filter()
    {
        using BatchTestContext context = new();
        List<BatchCreated> created = await CreateOrderedBatchesAsync(context, 15);

        for (int index = 0; index < created.Count; index++)
        {
            await context.RegisterAsync(
                created[index].BatchId,
                $"200{index:00}",
                email: $"persona{index:00}@ejemplo.test");
        }

        BatchHistoryPage matching = await context.History.QueryPageAsync(2, "persona");
        BatchHistoryPage mismatched = await context.History.QueryPageAsync(5, "persona");

        Assert.Equal(15, matching.TotalCount);
        Assert.Equal(2, matching.TotalPages);
        Assert.Equal(2, matching.Page);
        Assert.Equal(5, matching.Entries.Count);

        // Una página fuera del total se ajusta a la última página disponible.
        Assert.Equal(2, mismatched.Page);
        Assert.Equal(5, mismatched.Entries.Count);
    }

    [Fact]
    public async Task Query_order_breaks_date_ties_by_batch_id_descending()
    {
        using BatchTestContext context = new();
        DateTime sameDate = new(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        Batch first = await AddManualBatchAsync(context, "2026-11-001", 2026, 11, sameDate);
        Batch second = await AddManualBatchAsync(context, "2026-11-002", 2026, 11, sameDate);

        BatchHistoryPage page = await context.History.QueryPageAsync(1);

        Assert.Equal(new[] { second.Id, first.Id }, page.Entries.Select(entry => entry.BatchId));
    }

    [Fact]
    public async Task The_query_maps_the_send_start_and_duration_of_each_person()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync(2026, 11);
        string cedula = await context.RegisterAsync(created.BatchId, "8123456", email: "ana@ejemplo.test");
        DateTime started = new(2026, 11, 15, 11, 59, 0, DateTimeKind.Utc);

        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.ENVIANDO));

        using (AppDbContext db = context.Database.CreateContext())
        {
            BatchRecipient recipient = await db.BatchRecipients.SingleAsync();
            recipient.LastSendStartedAtUtc = started;
            await db.SaveChangesAsync();
        }

        BatchHistoryPage page = await context.History.QueryPageAsync(1);
        Assert.Empty(Assert.Single(page.Entries).Recipients);

        BatchHistoryRecipient row = Assert.Single(await context.History.QueryRecipientsAsync(created.BatchId));

        Assert.Equal(started, row.SendStartedAtUtc);
        Assert.Null(row.SendDurationMs);
        Assert.Equal(SendStatus.ENVIANDO, row.SendStatus);
    }

    [Fact]
    public async Task Query_orders_by_the_last_execution_start_over_the_creation_date()
    {
        using BatchTestContext context = new();
        BatchCreated resumed = await context.CreateAsync(2026, 10);
        BatchCreated plain = await context.CreateAsync(2026, 11);

        using (AppDbContext db = context.Database.CreateContext())
        {
            Batch resumedBatch = await db.Batches.Include(batch => batch.Executions)
                .SingleAsync(batch => batch.Id == resumed.BatchId);
            resumedBatch.CreatedAtUtc = new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc);
            resumedBatch.Executions.Single().StartedAtUtc = new DateTime(2026, 5, 10, 8, 0, 0, DateTimeKind.Utc);

            Batch plainBatch = await db.Batches.Include(batch => batch.Executions)
                .SingleAsync(batch => batch.Id == plain.BatchId);
            plainBatch.CreatedAtUtc = new DateTime(2026, 5, 5, 8, 0, 0, DateTimeKind.Utc);
            plainBatch.Executions.Single().StartedAtUtc = new DateTime(2026, 5, 5, 8, 0, 0, DateTimeKind.Utc);

            await db.SaveChangesAsync();
        }

        BatchHistoryPage page = await context.History.QueryPageAsync(1);

        Assert.Equal(new[] { resumed.BatchId, plain.BatchId }, page.Entries.Select(entry => entry.BatchId));
    }

    private static async Task<List<BatchCreated>> CreateOrderedBatchesAsync(BatchTestContext context, int count)
    {
        List<BatchCreated> created = new(count);

        for (int index = 0; index < count; index++)
        {
            created.Add(await context.CreateAsync(2026, 11));
        }

        DateTime baseDate = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        using AppDbContext db = context.Database.CreateContext();
        List<Batch> batches = await db.Batches.Include(batch => batch.Executions).ToListAsync();

        foreach (Batch batch in batches)
        {
            DateTime date = baseDate.AddMinutes(batch.Id);
            batch.CreatedAtUtc = date;

            foreach (BatchExecution execution in batch.Executions)
            {
                execution.StartedAtUtc = date;
            }
        }

        await db.SaveChangesAsync();

        return created;
    }

    private static async Task<Batch> AddManualBatchAsync(
        BatchTestContext context,
        string code,
        int periodYear,
        int periodMonth,
        DateTime createdUtc)
    {
        using AppDbContext db = context.Database.CreateContext();
        Batch batch = new()
        {
            Code = code,
            PeriodYear = periodYear,
            PeriodMonth = periodMonth,
            Status = BatchStatus.LISTO,
            CreatedAtUtc = createdUtc,
            CreatedBy = "prueba",
        };
        db.Batches.Add(batch);
        await db.SaveChangesAsync();

        return batch;
    }
}
