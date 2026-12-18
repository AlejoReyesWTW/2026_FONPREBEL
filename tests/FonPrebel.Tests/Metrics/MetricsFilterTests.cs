using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Metrics;

namespace FonPrebel.Tests.Metrics;

/// <summary>
/// S129 (spec 0.45): los indicadores se filtran por periodo (año y mes) además de por lote. Sin filtros son
/// acumulados de todo el histórico, el periodo acota las tarjetas a ese mes y se combina con el lote sin romper
/// la consulta única de destinatarios.
/// </summary>
public sealed class MetricsFilterTests
{
    [Fact]
    public async Task Without_filters_the_indicators_are_accumulated_over_the_whole_history()
    {
        FakeRecipients recipients = new(Recipients());
        MetricsViewModel screen = new(new FakeStateQuery(Batches()), recipients);

        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("3", Card(screen, "Lotes registrados").Value);
        Assert.Equal("4", Card(screen, "Destinatarios").Value);
        Assert.Equal(new[] { 1, 2, 3 }, recipients.LastBatchIds.OrderBy(id => id));
        Assert.Equal(0, recipients.SingleBatchCalls);
    }

    [Fact]
    public async Task The_period_list_starts_with_every_period_and_offers_the_months_that_exist()
    {
        FakeRecipients recipients = new(Recipients());
        MetricsViewModel screen = new(new FakeStateQuery(Batches()), recipients);

        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(PeriodFilterOption.AllPeriodsDisplay, screen.PeriodOptions[0].Display);
        Assert.Contains(screen.PeriodOptions, option => option.Display == "Octubre 2026");
        Assert.Contains(screen.PeriodOptions, option => option.Display == "Noviembre 2026");
        Assert.Equal(3, screen.PeriodOptions.Count);
    }

    [Fact]
    public async Task Choosing_a_period_narrows_every_indicator_to_that_year_and_month()
    {
        FakeRecipients recipients = new(Recipients());
        MetricsViewModel screen = new(new FakeStateQuery(Batches()), recipients);

        await screen.RefreshCommand.ExecuteAsync(null);

        screen.SelectedPeriod = screen.PeriodOptions.Single(option => option.Display == "Octubre 2026");

        await WaitUntilAsync(() => Card(screen, "Lotes registrados").Value == "1");

        Assert.Equal("2", Card(screen, "Destinatarios").Value);
        Assert.Equal(new[] { 3 }, recipients.LastBatchIds);
        Assert.Equal(0, recipients.SingleBatchCalls);

        // El desplegable de lote ofrece sólo los lotes del periodo elegido.
        Assert.Equal(
            new[] { PeriodFilterOption.AllPeriodsDisplay, "Todos los lotes" },
            new[] { screen.PeriodOptions[0].Display, screen.BatchOptions[0].Display });
        Assert.Equal(2, screen.BatchOptions.Count);
        Assert.Contains(screen.BatchOptions, option => option.Code == "2026-10-001");
        Assert.DoesNotContain(screen.BatchOptions, option => option.Code == "2026-11-001");
    }

    [Fact]
    public async Task The_period_filter_combines_with_the_batch_filter_without_a_query_per_batch()
    {
        FakeRecipients recipients = new(Recipients());
        MetricsViewModel screen = new(new FakeStateQuery(Batches()), recipients);

        await screen.RefreshCommand.ExecuteAsync(null);

        screen.SelectedPeriod = screen.PeriodOptions.Single(option => option.Display == "Noviembre 2026");

        await WaitUntilAsync(() => Card(screen, "Lotes registrados").Value == "2");

        screen.SelectedOption = screen.BatchOptions.Single(option => option.Code == "2026-11-002");

        await WaitUntilAsync(() => Card(screen, "Lotes registrados").Value == "1");

        // Un lote del periodo: una sola consulta de destinatarios con ese lote y ningún lote de otro mes.
        Assert.Equal(new[] { 2 }, recipients.LastBatchIds);
        Assert.Equal("1", Card(screen, "Destinatarios").Value);
        Assert.Equal(0, recipients.SingleBatchCalls);
        Assert.Contains("Noviembre 2026", Card(screen, "Destinatarios").Caption, StringComparison.Ordinal);

        // Al cambiar de periodo, un lote que no es de ese mes deja de filtrar.
        screen.SelectedPeriod = screen.PeriodOptions.Single(option => option.Display == "Octubre 2026");

        await WaitUntilAsync(() => recipients.LastBatchIds.SequenceEqual(new[] { 3 }));

        Assert.Equal(BatchFilterOption.AllBatchesDisplay, screen.SelectedOption?.Display);
        Assert.Equal("1", Card(screen, "Lotes registrados").Value);
        Assert.Equal("2", Card(screen, "Destinatarios").Value);
        Assert.Equal(0, recipients.SingleBatchCalls);
    }

    [Fact]
    public async Task Refreshing_does_not_modify_the_cards_collection_while_the_view_reads_it()
    {
        FakeRecipients recipients = new(Recipients());
        MetricsViewModel screen = new(new FakeStateQuery(Batches()), recipients);

        await screen.RefreshCommand.ExecuteAsync(null);

        // La vista está recorriendo la colección publicada cuando llega otro refresco en segundo plano.
        IReadOnlyList<MetricCard> before = screen.Cards.ToArray();
        using IEnumerator<MetricCard> reading = screen.Cards.GetEnumerator();

        Assert.True(reading.MoveNext());

        Task refresh = Task.Run(() => screen.RefreshCommand.ExecuteAsync(null));

        await refresh;

        List<string> titles = [reading.Current.Title];

        while (reading.MoveNext())
        {
            titles.Add(reading.Current.Title);
        }

        Assert.Equal(before.Select(card => card.Title), titles);
        Assert.Equal("3", Card(screen, "Lotes registrados").Value);
        Assert.Equal("4", Card(screen, "Destinatarios").Value);
    }

    private static BatchSummary[] Batches() =>
    [
        new(1, "2026-11-001", 2026, 11, BatchStatus.COMPLETADO, DateTime.UtcNow, 1),
        new(2, "2026-11-002", 2026, 11, BatchStatus.COMPLETADO, DateTime.UtcNow, 1),
        new(3, "2026-10-001", 2026, 10, BatchStatus.COMPLETADO, DateTime.UtcNow, 1),
    ];

    private static BatchRecipient[] Recipients() =>
    [
        Recipient(1, "1001", "a@ejemplo.test", SendStatus.ENVIADO),
        Recipient(2, "2001", "b@ejemplo.test", SendStatus.FALLIDO),
        Recipient(3, "3001", "c@ejemplo.test", SendStatus.ENVIADO),
        Recipient(3, "3002", "d@ejemplo.test", SendStatus.ENVIADO),
    ];

    private static BatchRecipient Recipient(int batchId, string cedula, string email, SendStatus send) =>
        new()
        {
            BatchId = batchId,
            Cedula = cedula,
            Email = email,
            SendStatus = send,
            PdfStatus = PdfStatus.GENERADO,
        };

    private static MetricCard Card(MetricsViewModel screen, string title) =>
        screen.Cards.Single(card => card.Title == title);

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMilliseconds = 5000)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);

        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                Assert.Fail($"La condición no se cumplió dentro de {timeoutMilliseconds} ms.");
            }

            await Task.Delay(10);
        }
    }
}
