using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Metrics;
using FonPrebel.Tests.Batches;

namespace FonPrebel.Tests.Metrics;

/// <summary>
/// S120 y S126: las cuentas del tablero de Métricas cuadran. El desglose de lotes suma el total y separa
/// cancelados, terminados por el analista y listos para reanudar; el de envíos reparte por el estado real de
/// envío más una línea propia para los que no tienen correo válido, sin repetir ni perder destinatarios, y sus
/// líneas suman lo mismo que el número grande; el de PDFs separa los descartados de los pendientes; y
/// «En curso» no repite «En ejecución».
/// </summary>
public sealed class MetricsTotalsTests
{
    private const string Scope = "todos los lotes";

    [Fact]
    public void Batch_breakdown_sums_the_total_and_separates_cancelled_terminated_and_ready()
    {
        BatchSummary[] batches =
        [
            Summary(1, BatchStatus.LISTO),
            Summary(2, BatchStatus.EJECUTANDO),
            Summary(3, BatchStatus.PAUSADO_POR_INCONSISTENCIA),
            Summary(4, BatchStatus.VALIDANDO_RECUPERACION),
            Summary(5, BatchStatus.LISTO_PARA_REANUDAR),
            Summary(6, BatchStatus.COMPLETADO),
            Summary(7, BatchStatus.CANCELADO),
            Summary(8, BatchStatus.CANCELADO_POR_ANALISTA),
            Summary(9, BatchStatus.TERMINADO_POR_ANALISTA),
        ];

        MetricsTotals totals = MetricsTotals.From(batches, [], failedBatchReads: 0);

        Assert.Equal(9, totals.BatchCount);
        Assert.Equal(2, totals.CancelledBatchCount);

        MetricCard card = Card(MetricsCardBuilder.Build(totals, Scope), "Lotes registrados");

        Assert.Equal("2", Detail(card, "Lotes cancelados"));
        Assert.Equal("1", Detail(card, "Lotes terminados por el analista"));
        Assert.Equal("2", Detail(card, "Lotes listos para reanudar"));
        Assert.Equal(9, DetailSum(card));
        Assert.Equal(int.Parse(card.Value, CultureInfo.InvariantCulture), DetailSum(card));
    }

    [Fact]
    public void Send_card_shows_the_confirmed_sent_emails_and_its_breakdown_partitions_every_recipient()
    {
        BatchRecipient[] recipients =
        [
            Recipient(1, "a@ejemplo.test", SendStatus.ENVIADO),
            Recipient(2, "b@ejemplo.test", SendStatus.FALLIDO),
            Recipient(3, "c@ejemplo.test", SendStatus.INCIERTO),
            Recipient(4, "d@ejemplo.test", SendStatus.ENVIANDO),
            Recipient(5, "e@ejemplo.test", SendStatus.PENDIENTE),
            Recipient(6, "f@ejemplo.test", SendStatus.PENDIENTE),
            Recipient(7, null, SendStatus.PENDIENTE),
            Recipient(8, string.Empty, SendStatus.PENDIENTE),
            Recipient(9, "   ", SendStatus.PENDIENTE),
            Recipient(10, "no-es-correo", SendStatus.PENDIENTE),
            Recipient(11, "tampoco-es-correo", SendStatus.ENVIADO),
        ];

        MetricsTotals totals = MetricsTotals.From([Summary(1, BatchStatus.LISTO)], recipients, failedBatchReads: 0);

        MetricCard card = Card(MetricsCardBuilder.Build(totals, Scope), "Correos");

        // S133: a la vista queda el total de correos confirmados como enviados; el desglose reparte a todos
        // los destinatarios considerados y los suma en su última línea.
        Assert.Equal("2", card.Value);
        Assert.Contains("confirmados como enviados", card.Caption, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("2", Detail(card, "Correos confirmados como enviados"));

        // Lo accionable sigue en su línea: los correos pendientes de enviar (correo válido y todavía sin salir).
        Assert.Equal("2", Detail(card, "Correos pendientes de enviar"));

        // El desglose reparte por el estado real de envío: un destinatario ya enviado cuenta como enviado
        // aunque su correo no tenga formato válido (S126).
        Assert.Equal("1", Detail(card, "Correos fallidos"));
        Assert.Equal("1", Detail(card, "Correos inciertos"));
        Assert.Equal("1", Detail(card, "Correos en envío"));
        Assert.Equal("4", Detail(card, "Destinatarios sin correo"));
        Assert.Equal("11", Detail(card, "Destinatarios considerados en el envío"));

        // Las líneas reparten a todos los destinatarios sin repetir ni perder a nadie: suman el total.
        const string ConsideredLine = "Destinatarios considerados en el envío";

        Assert.Equal(11, DetailSum(card, exclude: ConsideredLine));
        Assert.Equal(totals.RecipientCount, DetailSum(card, exclude: ConsideredLine));
    }

    [Fact]
    public void Pdf_breakdown_separates_discarded_from_pending()
    {
        BatchRecipient[] recipients =
        [
            Recipient(1, "a@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.GENERADO),
            Recipient(2, "b@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.GENERADO),
            Recipient(3, "c@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.PENDIENTE),
            Recipient(4, "d@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.PENDIENTE),
            Recipient(5, "e@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.PENDIENTE),
            Recipient(6, "f@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.FALLIDO),
            Recipient(7, "g@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.DESCARTADO),
            Recipient(8, "h@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.DESCARTADO),
            Recipient(9, "i@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.DESCARTADO),
            Recipient(10, "j@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.DESCARTADO),
        ];

        MetricsTotals totals = MetricsTotals.From([Summary(1, BatchStatus.LISTO)], recipients, failedBatchReads: 0);

        MetricCard card = Card(MetricsCardBuilder.Build(totals, Scope), "PDFs generados");

        Assert.Equal("2", card.Value);
        Assert.Equal("3", Detail(card, "PDFs pendientes"));
        Assert.Equal("1", Detail(card, "PDFs fallidos"));
        Assert.Equal("4", Detail(card, "PDFs descartados"));
    }

    [Fact]
    public void Executions_do_not_repeat_the_running_batch_count_as_running_executions()
    {
        MetricsTotals totals = MetricsTotals.Empty with { RunningBatchCount = 2, ExecutionCount = 5 };

        MetricCard card = Card(MetricsCardBuilder.Build(totals, Scope), "Ejecuciones");

        Assert.Equal("5", card.Value);
        Assert.DoesNotContain(card.Details, detail => detail.Label.Contains("en curso", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Refreshing_reads_all_recipients_in_a_single_service_call()
    {
        BatchSummary[] batches =
        [
            Summary(1, BatchStatus.COMPLETADO),
            Summary(2, BatchStatus.EJECUTANDO),
            Summary(3, BatchStatus.LISTO),
        ];
        FakeRecipients recipients = new(Array.Empty<BatchRecipient>());
        MetricsViewModel screen = new(new FakeStateQuery(batches), recipients);

        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(1, recipients.BatchRangeCalls);
        Assert.Equal(0, recipients.SingleBatchCalls);
        Assert.Equal(new[] { 1, 2, 3 }, recipients.LastBatchIds.OrderBy(id => id));
    }

    [Fact]
    public async Task The_store_reads_recipients_of_several_batches_in_a_single_query()
    {
        using BatchTestContext context = new();
        var first = await context.CreateAsync();
        var second = await context.CreateAsync();

        await context.RegisterAsync(first.BatchId, "1001");
        await context.RegisterAsync(first.BatchId, "1002");
        await context.RegisterAsync(second.BatchId, "2001");

        int before = context.Counting.Count;

        BatchOperationResult<IReadOnlyList<BatchRecipient>> listed = await context.Recipients.ListByBatchIdsAsync(
            new[] { first.BatchId, second.BatchId, 9999 });

        Assert.True(listed.Succeeded, listed.Detail);
        Assert.Equal(new[] { "1001", "1002", "2001" }, listed.Value!.Select(recipient => recipient.Cedula));
        Assert.Equal(1, context.Counting.Count - before);

        int after = context.Counting.Count;
        BatchOperationResult<IReadOnlyList<BatchRecipient>> none = await context.Recipients.ListByBatchIdsAsync([]);

        Assert.True(none.Succeeded, none.Detail);
        Assert.Empty(none.Value!);
        Assert.Equal(after, context.Counting.Count);
    }

    [Fact]
    public async Task A_failed_bulk_read_tells_how_many_batches_were_lost_and_the_card_shows_it()
    {
        BatchSummary[] batches =
        [
            Summary(1, BatchStatus.COMPLETADO),
            Summary(2, BatchStatus.EJECUTANDO),
            Summary(3, BatchStatus.LISTO),
        ];
        MetricsViewModel screen = new(new FakeStateQuery(batches), new FakeRecipients([]) { FailBatchRange = true });

        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.True(screen.HasReadError);
        Assert.Contains("3 lotes", screen.ReadErrorText, StringComparison.Ordinal);

        MetricCard card = Card(screen.Cards, "Destinatarios");

        Assert.False(string.IsNullOrWhiteSpace(card.Note), "La tarjeta debe decir cuántos lotes se perdieron.");
        Assert.Contains("3 lotes", card.Note!, StringComparison.Ordinal);
        Assert.True(card.HasDetail);

        MetricsViewModel single = new(
            new FakeStateQuery([Summary(9, BatchStatus.COMPLETADO)]),
            new FakeRecipients([]) { FailBatchRange = true });

        await single.RefreshCommand.ExecuteAsync(null);

        Assert.Contains("1 lote", single.ReadErrorText, StringComparison.Ordinal);
        Assert.Contains("1 lote", Card(single.Cards, "Destinatarios").Note!, StringComparison.Ordinal);
    }

    private static BatchSummary Summary(int id, BatchStatus status) =>
        new(id, $"2026-11-{id:000}", 2026, 11, status, DateTime.UtcNow, 1);

    private static BatchRecipient Recipient(
        int batchId,
        string? email,
        SendStatus send,
        PdfStatus pdf = PdfStatus.GENERADO) =>
        new()
        {
            BatchId = batchId,
            Cedula = "100" + batchId.ToString(CultureInfo.InvariantCulture),
            Email = email,
            SendStatus = send,
            PdfStatus = pdf,
        };

    private static MetricCard Card(IReadOnlyList<MetricCard> cards, string title) =>
        cards.Single(card => card.Title == title);

    private static string Detail(MetricCard card, string label) =>
        card.Details.Single(detail => detail.Label == label).Value;

    private static int DetailSum(MetricCard card, string? exclude = null) =>
        card.Details
            .Where(detail => detail.Label != exclude)
            .Sum(detail => int.Parse(detail.Value, CultureInfo.InvariantCulture));
}
