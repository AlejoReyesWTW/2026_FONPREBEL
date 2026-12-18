using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Metrics;

namespace FonPrebel.Tests.Metrics;

/// <summary>
/// S129 (spec 0.45): los indicadores de Métricas dicen algo real. Cada lote cerrado se clasifica en éxito total,
/// éxito parcial, fracaso o detenido/descartado por el analista, y el porcentaje muestra su numerador y su
/// denominador; los fallos se agrupan por causa sin perder ninguno; el tiempo medio por fase promedia lo
/// registrado y dice cuántas corridas ejecutaron cada fase.
/// </summary>
public sealed class MetricsOutcomeTests
{
    private const string Scope = "todos los lotes";
    private static readonly DateTime Start = new(2026, 11, 10, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_batch_with_every_generated_pdf_and_every_corresponding_email_is_a_total_success()
    {
        BatchRecipient[] recipients =
        [
            Recipient(1, "a@ejemplo.test", SendStatus.ENVIADO, PdfStatus.GENERADO),
            Recipient(1, "b@ejemplo.test", SendStatus.ENVIADO, PdfStatus.GENERADO),

            // Sin correo no es un fallo: nunca correspondía enviarle nada.
            Recipient(1, null, SendStatus.PENDIENTE, PdfStatus.GENERADO),
        ];

        MetricsTotals totals = MetricsTotals.From([Batch(1, BatchStatus.COMPLETADO)], recipients, failedBatchReads: 0);

        Assert.Equal(1, totals.SuccessTotalBatchCount);
        Assert.Equal(0, totals.SuccessPartialBatchCount);
        Assert.Equal(0, totals.FailedBatchCount);
        Assert.Equal(0, totals.AnalystStoppedBatchCount);
        Assert.Equal("1", Detail(Card(totals, "Éxito de los procesos"), "Lotes con éxito total"));
    }

    [Fact]
    public void Each_closed_batch_falls_in_one_of_the_four_groups_and_the_rate_shows_its_numerator_and_denominator()
    {
        BatchSummary[] batches =
        [
            Batch(1, BatchStatus.COMPLETADO),
            Batch(2, BatchStatus.COMPLETADO),
            Batch(3, BatchStatus.PAUSADO_POR_INCONSISTENCIA),
            Batch(4, BatchStatus.CANCELADO_POR_ANALISTA),
            Batch(5, BatchStatus.LISTO),
        ];
        BatchRecipient[] recipients =
        [
            Recipient(1, "a@ejemplo.test", SendStatus.ENVIADO, PdfStatus.GENERADO),
            Recipient(2, "b@ejemplo.test", SendStatus.ENVIADO, PdfStatus.GENERADO),
            Recipient(2, "c@ejemplo.test", SendStatus.FALLIDO, PdfStatus.GENERADO),
        ];

        MetricsTotals totals = MetricsTotals.From(batches, recipients, failedBatchReads: 0);

        Assert.Equal(1, totals.SuccessTotalBatchCount);
        Assert.Equal(1, totals.SuccessPartialBatchCount);
        Assert.Equal(1, totals.FailedBatchCount);
        Assert.Equal(1, totals.AnalystStoppedBatchCount);
        Assert.Equal(4, totals.ClosedBatchCount);

        MetricCard card = Card(totals, "Éxito de los procesos");

        Assert.False(card.IsPending);
        Assert.Equal("1 de 4 · 25 %", card.Value);
        Assert.Equal("1", Detail(card, "Lotes con éxito total"));
        Assert.Equal("1", Detail(card, "Lotes con éxito parcial"));
        Assert.Equal("1", Detail(card, "Lotes con fracaso"));
        Assert.Equal("1", Detail(card, "Lotes detenidos o descartados por el analista"));
        Assert.Equal("4", Detail(card, "Lotes cerrados"));
        Assert.Equal(4, DetailSum(card, exclude: "Lotes cerrados"));
        Assert.StartsWith("1 de 4", card.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void A_completed_batch_with_a_pdf_that_was_not_generated_is_a_partial_success()
    {
        BatchRecipient[] recipients =
        [
            Recipient(1, "a@ejemplo.test", SendStatus.ENVIADO, PdfStatus.GENERADO),
            Recipient(1, "b@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.FALLIDO),
        ];

        MetricsTotals totals = MetricsTotals.From([Batch(1, BatchStatus.COMPLETADO)], recipients, failedBatchReads: 0);

        Assert.Equal(0, totals.SuccessTotalBatchCount);
        Assert.Equal(1, totals.SuccessPartialBatchCount);
    }

    [Fact]
    public void A_completed_batch_with_a_valid_email_that_did_not_go_out_is_a_partial_success()
    {
        BatchRecipient[] recipients =
        [
            Recipient(1, "a@ejemplo.test", SendStatus.ENVIADO, PdfStatus.GENERADO),
            Recipient(1, "b@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.GENERADO),
        ];

        MetricsTotals totals = MetricsTotals.From([Batch(1, BatchStatus.COMPLETADO)], recipients, failedBatchReads: 0);

        Assert.Equal(0, totals.SuccessTotalBatchCount);
        Assert.Equal(1, totals.SuccessPartialBatchCount);

        BatchRecipient[] uncertain =
        [
            Recipient(1, "a@ejemplo.test", SendStatus.INCIERTO, PdfStatus.GENERADO),
        ];

        MetricsTotals uncertainTotals = MetricsTotals.From([Batch(1, BatchStatus.COMPLETADO)], uncertain, 0);

        Assert.Equal(1, uncertainTotals.SuccessPartialBatchCount);
    }

    [Fact]
    public void A_completed_batch_with_a_failed_phase_and_a_missing_pdf_is_a_partial_success_not_a_failure()
    {
        BatchSummary[] batches =
        [
            Batch(1, BatchStatus.COMPLETADO, Phase(3, PhaseStatus.FALLIDA, "PDF_INCOMPLETO", "faltaron PDFs")),
        ];
        BatchRecipient[] recipients =
        [
            Recipient(1, "a@ejemplo.test", SendStatus.ENVIADO, PdfStatus.GENERADO),
            Recipient(1, "b@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.PENDIENTE),
        ];

        MetricsTotals totals = MetricsTotals.From(batches, recipients, failedBatchReads: 0);

        // El ciclo terminó: una fase FALLIDA dentro de un lote COMPLETADO no lo vuelve fracaso.
        Assert.Equal(0, totals.FailedBatchCount);
        Assert.Equal(1, totals.SuccessPartialBatchCount);
        Assert.Equal(0, totals.SuccessTotalBatchCount);
        Assert.Equal("1", Detail(Card(totals, "Éxito de los procesos"), "Lotes con éxito parcial"));

        // La misma fase FALLIDA sí cuenta, en cambio, como fallo por causa: son dos indicadores distintos.
        Assert.Equal("2", Detail(Card(totals, "Fallos por causa"), "Fallos por falta de PDF"));
    }

    [Fact]
    public void A_completed_batch_with_a_failed_phase_but_everything_generated_and_sent_is_a_total_success()
    {
        BatchSummary[] batches =
        [
            Batch(1, BatchStatus.COMPLETADO, Phase(3, PhaseStatus.FALLIDA, "PDF_INCOMPLETO", "aviso de fase")),
        ];
        BatchRecipient[] recipients =
        [
            Recipient(1, "a@ejemplo.test", SendStatus.ENVIADO, PdfStatus.GENERADO),
            Recipient(1, "b@ejemplo.test", SendStatus.ENVIADO, PdfStatus.GENERADO),
            Recipient(1, null, SendStatus.PENDIENTE, PdfStatus.GENERADO),
        ];

        MetricsTotals totals = MetricsTotals.From(batches, recipients, failedBatchReads: 0);

        Assert.Equal(1, totals.SuccessTotalBatchCount);
        Assert.Equal(0, totals.SuccessPartialBatchCount);
        Assert.Equal(0, totals.FailedBatchCount);
        Assert.Equal("1", Detail(Card(totals, "Éxito de los procesos"), "Lotes con éxito total"));
    }

    [Fact]
    public void A_batch_that_never_got_processed_is_a_failure_and_one_stopped_by_the_analyst_neither_success_nor_failure()
    {
        BatchSummary[] batches =
        [
            Batch(1, BatchStatus.PAUSADO_POR_INCONSISTENCIA),
            Batch(2, BatchStatus.VALIDANDO_RECUPERACION),
            Batch(3, BatchStatus.CANCELADO),
            Batch(4, BatchStatus.TERMINADO_POR_ANALISTA),
            Batch(5, BatchStatus.CANCELADO_POR_ANALISTA),
        ];

        MetricsTotals totals = MetricsTotals.From(batches, [], failedBatchReads: 0);

        Assert.Equal(3, totals.FailedBatchCount);
        Assert.Equal(2, totals.AnalystStoppedBatchCount);
        Assert.Equal(0, totals.SuccessTotalBatchCount);
        Assert.Equal(5, totals.ClosedBatchCount);

        // El porcentaje sigue siendo éxito total sobre lotes cerrados: sin éxitos totales no hay porcentaje falso.
        Assert.Equal("0 de 5 · 0 %", Card(totals, "Éxito de los procesos").Value);
    }

    [Fact]
    public void A_batch_still_in_progress_stays_out_of_the_success_rate()
    {
        BatchSummary[] batches =
        [
            Batch(1, BatchStatus.LISTO),
            Batch(2, BatchStatus.EJECUTANDO),
            Batch(3, BatchStatus.LISTO_PARA_REANUDAR),
        ];

        MetricsTotals totals = MetricsTotals.From(batches, [], failedBatchReads: 0);

        Assert.Equal(0, totals.ClosedBatchCount);

        MetricCard card = Card(totals, "Éxito de los procesos");

        Assert.Equal(MetricsCardBuilder.NoValue, card.Value);
        Assert.Contains("no se calcula el porcentaje", card.Caption, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(card.Note));
    }

    [Fact]
    public void Every_failure_is_counted_once_in_its_cause_and_none_is_lost()
    {
        BatchSummary[] batches =
        [
            Batch(
                1,
                BatchStatus.COMPLETADO,
                Phase(3, PhaseStatus.FALLIDA, "PDF_INCOMPLETO", "Faltan PDFs por generar."),
                Phase(4, PhaseStatus.FALLIDA, "SESION_CADUCADA", "La sesión de Outlook caducó."),
                Phase(2, PhaseStatus.FALLIDA, "COLUMNAS", "Faltan columnas en la hoja.")),
            Batch(2, BatchStatus.COMPLETADO),
        ];
        BatchRecipient[] recipients =
        [
            Failed(1, "a@ejemplo.test", "No se pudo adjuntar el PDF en Outlook."),
            Failed(1, "b@ejemplo.test", "No se pudo confirmar el destinatario en Outlook."),
            Failed(1, "c@ejemplo.test", "No se pudo escribir el asunto en Outlook."),
            Failed(1, "d@ejemplo.test", "No se pudo pulsar el botón «Enviar» de Outlook."),
            Failed(1, "e@ejemplo.test", "No se pudo escribir el cuerpo del correo en Outlook."),
            Failed(1, "f@ejemplo.test", null),
            Recipient(2, null, SendStatus.PENDIENTE, PdfStatus.GENERADO),
            Recipient(2, "g@ejemplo.test", SendStatus.PENDIENTE, PdfStatus.PENDIENTE),
            Recipient(2, "h@ejemplo.test", SendStatus.INCIERTO, PdfStatus.GENERADO, "quedó a medias en una corrida anterior"),
        ];

        MetricsTotals totals = MetricsTotals.From(batches, recipients, failedBatchReads: 0);

        MetricCard card = Card(totals, "Fallos por causa");

        Assert.False(card.IsPending);
        Assert.Equal("12", card.Value);
        Assert.Equal("1", Detail(card, "Fallos por falta de correo"));
        Assert.Equal("2", Detail(card, "Fallos por falta de PDF"));
        Assert.Equal("1", Detail(card, "Fallos al adjuntar el PDF"));
        Assert.Equal("1", Detail(card, "Fallos al confirmar el destinatario"));
        Assert.Equal("1", Detail(card, "Fallos al escribir el asunto"));
        Assert.Equal("1", Detail(card, "Fallos al pulsar «Enviar»"));
        Assert.Equal("1", Detail(card, "Fallos por sesión de correo caída"));
        Assert.Equal("4", Detail(card, "Fallos por otros motivos"));

        // Ningún fallo se pierde: las categorías suman el número grande de la tarjeta.
        Assert.Equal(12, DetailSum(card));
        Assert.Equal(int.Parse(card.Value, CultureInfo.InvariantCulture), DetailSum(card));
    }

    [Fact]
    public void Without_failures_the_card_says_so_and_still_shows_every_cause_in_zero()
    {
        MetricsTotals totals = MetricsTotals.From([Batch(1, BatchStatus.COMPLETADO)], [], failedBatchReads: 0);

        MetricCard card = Card(totals, "Fallos por causa");

        Assert.Equal("0", card.Value);
        Assert.Contains("sin fallos", card.Caption, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(8, card.Details.Count);
        Assert.All(card.Details, detail => Assert.Equal("0", detail.Value));
        Assert.Equal("0", Detail(card, "Fallos por otros motivos"));
    }

    [Fact]
    public void The_average_time_per_phase_averages_what_was_recorded_and_says_how_many_runs_executed_it()
    {
        BatchSummary[] batches =
        [
            Batch(
                1,
                BatchStatus.COMPLETADO,
                Phase(1, PhaseStatus.COMPLETADA, elapsed: TimeSpan.FromSeconds(10)),
                Phase(2, PhaseStatus.PENDIENTE),
                Phase(3, PhaseStatus.COMPLETADA, elapsed: TimeSpan.FromSeconds(60)),
                Phase(4, PhaseStatus.COMPLETADA, started: null, finished: null)),
            Batch(
                2,
                BatchStatus.COMPLETADO,
                Phase(1, PhaseStatus.COMPLETADA, elapsed: TimeSpan.FromSeconds(30)),
                Phase(5, PhaseStatus.COMPLETADA, started: null, finished: null)),
        ];

        MetricsTotals totals = MetricsTotals.From(batches, [], failedBatchReads: 0);

        Assert.Equal(2, totals.PhaseAverages.Count);

        MetricCard card = Card(totals, "Tiempo medio por fase");

        Assert.False(card.IsPending);
        Assert.NotEqual(MetricsCardBuilder.NoValue, card.Value);
        Assert.Equal(2, card.Details.Count);
        Assert.Equal("20 s · 2 corridas", Detail(card, "Fase 1 · Consolidación"));
        Assert.Equal("1 min · 1 corrida", Detail(card, "Fase 3 · Generación de PDFs"));

        // Las fases que ninguna corrida ejecutó no se inventan.
        Assert.DoesNotContain(card.Details, detail => detail.Label.StartsWith("Fase 2", StringComparison.Ordinal));
        Assert.DoesNotContain(card.Details, detail => detail.Label.StartsWith("Fase 4", StringComparison.Ordinal));
        Assert.DoesNotContain(card.Details, detail => detail.Label.StartsWith("Fase 5", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_recorded_phases_the_average_time_card_says_why_there_is_no_number()
    {
        MetricsTotals totals = MetricsTotals.From(
            [Batch(1, BatchStatus.LISTO, Phase(1, PhaseStatus.PENDIENTE))],
            [],
            failedBatchReads: 0);

        MetricCard card = Card(totals, "Tiempo medio por fase");

        Assert.Equal(MetricsCardBuilder.NoValue, card.Value);
        Assert.Contains("no se calcula el promedio", card.Caption, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(card.Details);
    }

    private static BatchSummary Batch(int id, BatchStatus status, params PhaseSnapshot[] phases) =>
        new(id, $"2026-11-{id:000}", 2026, 11, status, Start, 1, phases);

    private static PhaseSnapshot Phase(
        int phase,
        PhaseStatus status,
        string? code = null,
        string? message = null,
        TimeSpan? elapsed = null,
        DateTime? started = null,
        DateTime? finished = null)
    {
        DateTime? start = started;

        if (started is null && finished is null && elapsed is not null)
        {
            start = Start;
            finished = Start + elapsed.Value;
        }

        return new PhaseSnapshot(phase, status, 0, null, start, finished, code, message);
    }

    private static BatchRecipient Recipient(
        int batchId,
        string? email,
        SendStatus send,
        PdfStatus pdf,
        string? errorMessage = null) =>
        new()
        {
            BatchId = batchId,
            Cedula = "100" + batchId.ToString(CultureInfo.InvariantCulture),
            Email = email,
            SendStatus = send,
            PdfStatus = pdf,
            LastErrorMessage = errorMessage,
        };

    private static BatchRecipient Failed(int batchId, string email, string? message) =>
        Recipient(batchId, email, SendStatus.FALLIDO, PdfStatus.GENERADO, message);

    private static MetricCard Card(MetricsTotals totals, string title) =>
        MetricsCardBuilder.Build(totals, Scope).Single(card => card.Title == title);

    private static string Detail(MetricCard card, string label) =>
        card.Details.Single(detail => detail.Label == label).Value;

    private static int DetailSum(MetricCard card, string? exclude = null) =>
        card.Details
            .Where(detail => detail.Label != exclude)
            .Sum(detail => int.Parse(detail.Value, CultureInfo.InvariantCulture));
}
