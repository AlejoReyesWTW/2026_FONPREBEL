using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Metrics;
using FonPrebel.Tests.Batches;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// Tablero de Métricas (ficha V5, §2.22): los números salen de SQLite, un cero es un cero, el porcentaje de
/// éxito muestra su denominador y las familias que el spec deja pendientes se muestran con su motivo en
/// lugar de con una cifra inventada.
/// </summary>
public sealed class MetricsBoardTests
{
    private const string Scope = "todos los lotes";

    [Fact]
    public void Families_the_spec_leaves_undefined_are_shown_as_pending_with_a_reason_instead_of_a_number()
    {
        IReadOnlyList<MetricCard> cards = MetricsCardBuilder.Build(MetricsTotals.Empty, Scope);

        MetricCard pending = Assert.Single(cards, card => card.IsPending);

        // S129: éxito de los procesos, fallos por causa y tiempo medio por fase ya se calculan; sólo la
        // comparación entre periodos sigue pendiente de definir en la especificación.
        Assert.Equal("Comparación entre periodos", pending.Title);
        Assert.Equal(MetricsCardBuilder.NoValue, pending.Value);
        Assert.Equal(MetricsCardBuilder.PendingCaption, pending.Caption);
        Assert.False(string.IsNullOrWhiteSpace(pending.Note), $"La tarjeta '{pending.Title}' no explica por qué está pendiente.");
    }

    [Fact]
    public void A_real_zero_is_shown_as_zero_but_the_success_rate_is_never_a_false_zero()
    {
        IReadOnlyList<MetricCard> cards = MetricsCardBuilder.Build(MetricsTotals.Empty, Scope);

        Assert.Equal("0", Card(cards, "Lotes registrados").Value);
        Assert.Equal("0", Card(cards, "Envíos").Value);

        MetricCard success = Card(cards, "Éxito de los envíos");

        Assert.Equal(MetricsCardBuilder.NoValue, success.Value);
        Assert.Contains("no se calcula el porcentaje", success.Caption, StringComparison.Ordinal);
    }

    [Fact]
    public void An_uncertain_send_is_counted_in_the_denominator_and_never_as_a_success()
    {
        MetricsTotals totals = MetricsTotals.Empty with { SendSent = 2, SendUncertain = 1 };

        MetricCard success = Card(MetricsCardBuilder.Build(totals, Scope), "Éxito de los envíos");

        Assert.StartsWith("2 de 3", success.Value, StringComparison.Ordinal);
        Assert.Equal("2", Detail(success, "Envíos confirmados"));
        Assert.Equal("3", Detail(success, "Envíos con resultado"));
    }

    [Fact]
    public async Task The_screen_counts_the_batches_and_recipients_that_exist_in_the_database()
    {
        using BatchTestContext context = new();
        var created = await context.CreateAsync();

        await context.RegisterAsync(created.BatchId, "1032456789");

        MetricsViewModel screen = new(context.State, context.Recipients);

        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.False(screen.HasReadError);
        Assert.NotEmpty(screen.Cards);
        Assert.Equal("1", Card(screen.Cards, "Lotes registrados").Value);
        Assert.Equal("1", Card(screen.Cards, "Destinatarios").Value);
        Assert.Equal("1", Detail(Card(screen.Cards, "Destinatarios"), "Destinatarios con correo registrado"));
        // S126: cuando la consulta masiva sí se pudo leer, la tarjeta no lleva aviso de lotes perdidos.
        Assert.Null(Card(screen.Cards, "Destinatarios").Note);
    }

    [Fact]
    public async Task The_real_database_feeds_the_phase_times_and_the_period_filter_narrows_them()
    {
        using BatchTestContext context = new();
        var november = await context.CreateAsync(2026, 11);
        var october = await context.CreateAsync(2026, 10);
        DateTime start = new(2026, 11, 10, 8, 0, 0, DateTimeKind.Utc);

        await StampPhaseAsync(context, november.ExecutionId, start, start.AddSeconds(40));
        await StampPhaseAsync(context, october.ExecutionId, start, start.AddSeconds(20));

        MetricsViewModel screen = new(context.State, context.Recipients);

        await screen.RefreshCommand.ExecuteAsync(null);

        MetricCard card = Card(screen.Cards, "Tiempo medio por fase");

        Assert.Equal("30 s · 2 corridas", Detail(card, "Fase 1 · Consolidación"));

        screen.SelectedPeriod = screen.PeriodOptions.Single(option => option.Display == "Octubre 2026");

        await WaitUntilAsync(() => Card(screen.Cards, "Lotes registrados").Value == "1");

        Assert.Equal("20 s · 1 corrida", Detail(Card(screen.Cards, "Tiempo medio por fase"), "Fase 1 · Consolidación"));
    }

    [Fact]
    public void Every_detail_line_names_what_it_counts_so_it_reads_without_the_card_above()
    {
        MetricsTotals totals = MetricsTotals.Empty with { BatchCount = 3, SendSent = 2, PdfGenerated = 5 };

        IReadOnlyList<MetricCard> cards = MetricsCardBuilder.Build(totals, Scope);

        Assert.All(Card(cards, "Envíos").Details, detail => Assert.True(
            detail.Label.Contains("Correo", StringComparison.OrdinalIgnoreCase)
                || detail.Label.Contains("Destinatario", StringComparison.OrdinalIgnoreCase),
            $"La línea '{detail.Label}' no dice por sí sola de qué habla."));
        Assert.All(Card(cards, "PDFs").Details, detail =>
            Assert.StartsWith("PDFs ", detail.Label, StringComparison.Ordinal));
        Assert.All(Card(cards, "Lotes registrados").Details, detail =>
            Assert.StartsWith("Lotes ", detail.Label, StringComparison.Ordinal));
        Assert.All(Card(cards, "Destinatarios").Details, detail =>
            Assert.StartsWith("Destinatarios ", detail.Label, StringComparison.Ordinal));
    }

    private static MetricCard Card(IReadOnlyList<MetricCard> cards, string title) =>
        cards.Single(card => card.Title == title);

    /// <summary>Deja la fase 1 con sus horas de inicio y fin, como cuando una corrida la ejecutó de verdad.</summary>
    private static async Task StampPhaseAsync(
        BatchTestContext context,
        int executionId,
        DateTime started,
        DateTime finished)
    {
        await using AppDbContext database = await context.Database.Factory.CreateDbContextAsync();
        PhaseExecution phase = await database.PhaseExecutions
            .SingleAsync(row => row.BatchExecutionId == executionId && row.Phase == 1);

        phase.Status = PhaseStatus.COMPLETADA;
        phase.StartedAtUtc = started;
        phase.FinishedAtUtc = finished;

        await database.SaveChangesAsync();
    }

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

    private static string Detail(MetricCard card, string label) =>
        card.Details.Single(detail => detail.Label == label).Value;
}
