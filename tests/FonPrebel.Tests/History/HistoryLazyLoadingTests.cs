using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.History;
using FonPrebel.Tests.Batches;
using Microsoft.EntityFrameworkCore;
using static FonPrebel.Tests.History.HistoryTestData;

namespace FonPrebel.Tests.History;

/// <summary>
/// S140 (T86): la carga del Historial es perezosa en dos niveles. La página de lotes trae los agregados
/// calculados en la base y llega sin personas; las personas de un lote se piden sólo cuando su fila se abre y,
/// en cada refresco automático, sólo se vuelven a pedir las del lote que sigue abierto.
/// </summary>
public sealed class HistoryLazyLoadingTests
{
    [Fact]
    public async Task S140_page_comes_without_people_and_its_aggregates_match_the_in_memory_calculation()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync(2026, 11);

        string pending = await context.RegisterAsync(created.BatchId, "1000001");
        string sending = await context.RegisterAsync(created.BatchId, "1000002");
        string sent = await context.RegisterAsync(created.BatchId, "1000003");
        string failed = await context.RegisterAsync(created.BatchId, "1000004");
        string uncertain = await context.RegisterAsync(created.BatchId, "1000005");

        await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(created.BatchId, pending, PdfStatus.GENERADO));
        await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(created.BatchId, sent, PdfStatus.GENERADO));
        await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(created.BatchId, failed, PdfStatus.FALLIDO));
        await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(created.BatchId, uncertain, PdfStatus.GENERADO));

        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, sending, SendStatus.ENVIANDO));
        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(
                created.BatchId,
                sent,
                SendStatus.ENVIADO,
                ConfirmedAtUtc: DateTime.UtcNow));
        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(
                created.BatchId,
                failed,
                SendStatus.FALLIDO,
                ErrorMessage: "No se pudo agregar la copia (CC) en Outlook."));
        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(
                created.BatchId,
                uncertain,
                SendStatus.INCIERTO,
                ErrorMessage: "Sin confirmación del envío."));

        BatchHistoryPage page = await context.History.QueryPageAsync(1);
        BatchHistoryEntry entry = Assert.Single(page.Entries);

        // S140: la lista de lotes no materializa las personas.
        Assert.Empty(entry.Recipients);

        // La misma base leída con el cálculo en memoria de siempre (ListBatchesAsync) da los mismos números.
        BatchHistoryEntry inMemory = Assert.Single(await context.History.ListBatchesAsync());

        Assert.NotEmpty(inMemory.Recipients);
        Assert.Equal(inMemory.Emails, entry.Emails);
        Assert.Equal(inMemory.PdfGeneratedCount, entry.PdfGeneratedCount);
        Assert.Equal(inMemory.TotalRecipientCount, entry.TotalRecipientCount);

        // Y los números son los de la definición: un INCIERTO no cuenta como enviado.
        Assert.Equal(new BatchEmailCounts(Sent: 1, Pending: 1, Sending: 1, Failed: 1, Uncertain: 1), entry.Emails);
        Assert.Equal(3, entry.PdfGeneratedCount);
        Assert.Equal(5, entry.TotalRecipientCount);
    }

    [Fact]
    public async Task S140_query_recipients_returns_only_the_requested_batch_ordered_with_its_send_timing()
    {
        using BatchTestContext context = new();
        BatchCreated first = await context.CreateAsync(2026, 10);
        BatchCreated second = await context.CreateAsync(2026, 11);
        DateTime started = new(2026, 11, 15, 11, 59, 0, DateTimeKind.Utc);

        await context.RegisterAsync(first.BatchId, "9000002", email: "dos@ejemplo.test");
        await context.RegisterAsync(first.BatchId, "9000001", email: "uno@ejemplo.test");
        await context.RegisterAsync(second.BatchId, "9000003", email: "tres@ejemplo.test");

        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(first.BatchId, "9000001", SendStatus.ENVIANDO));
        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(first.BatchId, "9000002", SendStatus.FALLIDO, ErrorMessage: "motivo"));

        using (var db = context.Database.CreateContext())
        {
            var sending = await db.BatchRecipients.SingleAsync(item => item.Cedula == "9000001");
            sending.LastSendStartedAtUtc = started;
            var failed = await db.BatchRecipients.SingleAsync(item => item.Cedula == "9000002");
            failed.LastSendDurationMs = 12_400;
            await db.SaveChangesAsync();
        }

        IReadOnlyList<BatchHistoryRecipient> people = await context.History.QueryRecipientsAsync(first.BatchId);

        Assert.Equal(new[] { "9000001", "9000002" }, people.Select(person => person.Cedula).ToArray());

        Assert.Equal(SendStatus.ENVIANDO, people[0].SendStatus);
        Assert.Equal(started, people[0].SendStartedAtUtc);
        Assert.Null(people[0].SendDurationMs);
        Assert.Equal(SendStatus.FALLIDO, people[1].SendStatus);
        Assert.Equal(12_400, people[1].SendDurationMs);
        Assert.Equal("motivo", people[1].LastErrorMessage);
        Assert.DoesNotContain(people, person => person.Cedula == "9000003");
        Assert.Empty(await context.History.QueryRecipientsAsync(second.BatchId + 1000));
    }

    [Fact]
    public async Task S140_expanding_a_row_queries_only_that_batch_and_shows_loading_until_people_arrive()
    {
        BatchHistoryEntry[] data =
        [
            Entry(
                2,
                "FP-2026-11-002",
                recipients:
                [
                    new BatchHistoryRecipient("2000002", "Ana María", "ana@ejemplo.test", PdfStatus.GENERADO, SendStatus.ENVIADO, null),
                ]),
            Entry(
                1,
                "FP-2026-11-001",
                recipients:
                [
                    new BatchHistoryRecipient("1000001", "Luis Gómez", "luis@ejemplo.test", PdfStatus.GENERADO, SendStatus.PENDIENTE, null),
                ]),
        ];
        StubHistoryQuery query = new(() => data);
        TaskCompletionSource<IReadOnlyList<BatchHistoryRecipient>> pending =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        query.RecipientHandler = (batchId, _) => batchId == 2
            ? pending.Task
            : Task.FromResult<IReadOnlyList<BatchHistoryRecipient>>([]);

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);
        query.ResetRequests();
        query.ResetRecipientRequests();

        HistoryBatchRow opened = viewModel.Batches.Single(row => row.BatchId == 2);
        HistoryBatchRow closed = viewModel.Batches.Single(row => row.BatchId == 1);

        Assert.Equal("Cargando personas…", opened.EmptyRecipientsText);
        Assert.Empty(opened.Recipients);

        opened.IsExpanded = true;

        // Una sola consulta de personas, para ese lote; no se vuelve a pedir la página.
        Assert.Equal(new[] { 2 }, query.RecipientRequests);
        Assert.Empty(query.Requests);
        Assert.Equal("Cargando personas…", opened.EmptyRecipientsText);
        Assert.Empty(opened.Recipients);

        pending.SetResult(data[0].Recipients);

        await WaitUntilAsync(() => opened.Recipients.Count == 1);

        Assert.Equal("2000002", Assert.Single(opened.Recipients).Cedula);
        Assert.Empty(closed.Recipients);
        Assert.Empty(query.Requests);

        // Colapsar no gasta ninguna consulta.
        opened.IsExpanded = false;
        Assert.Equal(new[] { 2 }, query.RecipientRequests);
    }

    [Fact]
    public async Task S140_an_open_batch_without_people_shows_sin_personas_once_its_people_arrive()
    {
        StubHistoryQuery query = new(() => [Entry(5, "FP-2026-11-005")]);

        using HistoryViewModel viewModel = new(query);
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Assert.Equal("Cargando personas…", row.EmptyRecipientsText);

        row.IsExpanded = true;

        await WaitUntilAsync(() => row.EmptyRecipientsText == "Sin personas");
        Assert.False(row.HasRecipients);
        Assert.Empty(row.Recipients);
    }

    [Fact]
    public async Task S140_automatic_refresh_asks_for_the_people_of_the_open_batch_only()
    {
        BatchHistoryEntry[] data =
        [
            Entry(
                3,
                "FP-2026-11-003",
                emails: Emails(pending: 1),
                recipients:
                [
                    new BatchHistoryRecipient("3000003", "Carlos Ruiz", "carlos@ejemplo.test", PdfStatus.GENERADO, SendStatus.PENDIENTE, null),
                ]),
            Entry(
                2,
                "FP-2026-11-002",
                emails: Emails(pending: 1),
                recipients:
                [
                    new BatchHistoryRecipient("2000002", "Ana María", "ana@ejemplo.test", PdfStatus.GENERADO, SendStatus.PENDIENTE, null),
                ]),
            Entry(
                1,
                "FP-2026-11-001",
                emails: Emails(pending: 1),
                recipients:
                [
                    new BatchHistoryRecipient("1000001", "Luis Gómez", "luis@ejemplo.test", PdfStatus.GENERADO, SendStatus.PENDIENTE, null),
                ]),
        ];
        StubHistoryQuery query = new(() => data);

        using HistoryViewModel viewModel = new(query);
        viewModel.RefreshInterval = TimeSpan.FromMilliseconds(40);
        await RefreshAsync(viewModel);

        HistoryBatchRow opened = viewModel.Batches.Single(row => row.BatchId == 2);
        opened.IsExpanded = true;
        await WaitUntilAsync(() => opened.Recipients.Count == 1);

        query.ResetRequests();
        query.ResetRecipientRequests();

        // El refresco cambia el lote cerrado y el lote abierto.
        data[0] = data[0] with
        {
            Emails = Emails(failed: 2),
            Recipients =
            [
                new BatchHistoryRecipient(
                    "3000003",
                    "Carlos Ruiz",
                    "carlos@ejemplo.test",
                    PdfStatus.GENERADO,
                    SendStatus.FALLIDO,
                    "motivo del lote cerrado"),
                new BatchHistoryRecipient(
                    "3000004",
                    "Otra Persona",
                    "otra@ejemplo.test",
                    PdfStatus.GENERADO,
                    SendStatus.FALLIDO,
                    "motivo del lote cerrado"),
            ],
        };
        data[1] = data[1] with
        {
            Emails = Emails(sending: 1),
            Recipients =
            [
                new BatchHistoryRecipient(
                    "2000002",
                    "Ana María",
                    "ana@ejemplo.test",
                    PdfStatus.GENERADO,
                    SendStatus.ENVIANDO,
                    null,
                    DateTime.UtcNow.AddSeconds(-5.0),
                    null),
            ],
        };

        viewModel.Activate();

        await WaitUntilAsync(
            () => query.RecipientRequests.Contains(2)
                && opened.Recipients.Count == 1
                && opened.Recipients[0].StatusLabel == "Enviando",
            timeoutMilliseconds: 3000);
        await WaitUntilAsync(() => query.Requests.Count >= 2, timeoutMilliseconds: 3000);

        HistoryBatchRow closed = viewModel.Batches.Single(row => row.BatchId == 3);

        Assert.Contains("2 fallidos", closed.EmailsText, StringComparison.Ordinal);
        Assert.Empty(closed.Recipients);
        Assert.NotEmpty(query.RecipientRequests);
        Assert.All(query.RecipientRequests, batchId => Assert.Equal(2, batchId));

        viewModel.Deactivate();
    }
}
