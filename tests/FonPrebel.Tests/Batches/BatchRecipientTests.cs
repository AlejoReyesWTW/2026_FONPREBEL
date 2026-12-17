using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Batches;

/// <summary>
/// S8 (§2.8 reglas 6, 11 y 12; Anexo F.9): destinatarios con cédula normalizada y clave única, y las
/// reglas de no duplicación consultables: un correo confirmado no se reenvía, un envío incierto no se
/// informa como enviado y un PDF generado no se regenera.
/// </summary>
public sealed class BatchRecipientTests
{
    [Fact]
    public async Task Register_normalizes_the_cedula_and_rejects_a_duplicate_key()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync();

        await context.RegisterAsync(created.BatchId, "8.123.456");

        BatchOperationResult duplicate = await context.Recipients.RegisterAsync(
            created.BatchId,
            new[] { new RecipientRegistration("8123456", "Otro nombre") });

        Assert.Equal(BatchOutcome.DuplicateRecipient, duplicate.Outcome);

        IReadOnlyList<BatchRecipient> recipients = (await context.Recipients.ListAsync(created.BatchId)).Value!;
        BatchRecipient recipient = Assert.Single(recipients);
        Assert.Equal("8123456", recipient.Cedula);
        Assert.Equal("Jubilado de Prueba", recipient.FullName);
        Assert.Equal(PdfStatus.PENDIENTE, recipient.PdfStatus);
        Assert.Equal(SendStatus.PENDIENTE, recipient.SendStatus);
    }

    [Fact]
    public async Task Register_rejects_a_request_that_repeats_a_cedula_inside_itself()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync();

        BatchOperationResult result = await context.Recipients.RegisterAsync(
            created.BatchId,
            new[]
            {
                new RecipientRegistration("8.123.456"),
                new RecipientRegistration("8123456"),
            });

        Assert.Equal(BatchOutcome.DuplicateRecipient, result.Outcome);
        Assert.Empty((await context.Recipients.ListAsync(created.BatchId)).Value!);
    }

    [Fact]
    public async Task Confirmed_recipients_are_excluded_from_resendable_and_uncertain_ones_are_not_sent()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync();

        string confirmed = await context.RegisterAsync(created.BatchId, "1.111.111");
        string uncertain = await context.RegisterAsync(created.BatchId, "2.222.222");
        string pending = await context.RegisterAsync(created.BatchId, "3.333.333");
        string failed = await context.RegisterAsync(created.BatchId, "4.444.444");

        await MarkSentAsync(context, created.BatchId, confirmed);
        await MarkAsync(context, created.BatchId, uncertain, SendStatus.INCIERTO);
        await MarkAsync(context, created.BatchId, failed, SendStatus.FALLIDO);

        IReadOnlyList<BatchRecipient> resendable = (await context.Recipients.ListResendableAsync(created.BatchId)).Value!;
        IReadOnlyList<BatchRecipient> sent = (await context.Recipients.ListConfirmedSentAsync(created.BatchId)).Value!;

        // S114: los INCIERTO se reintentan igual que los FALLIDO; los ENVIADO nunca vuelven a ser reenviables.
        Assert.Equal(
            new[] { failed, pending, uncertain }.Order(StringComparer.Ordinal),
            resendable.Select(recipient => recipient.Cedula));
        Assert.DoesNotContain(resendable, recipient => recipient.Cedula == confirmed);

        Assert.Equal(new[] { confirmed }, sent.Select(recipient => recipient.Cedula));
        Assert.DoesNotContain(sent, recipient => recipient.Cedula == uncertain);

        // El incierto no se informa como enviado: sigue siendo un resultado sin confirmación (§2.8 regla 12).
        Assert.False(context.Policy.IsReportedAsSent(SendStatus.INCIERTO));
        Assert.True(context.Policy.IsReportedAsSent(SendStatus.ENVIADO));
    }

    [Fact]
    public async Task Generated_pdfs_are_excluded_from_regenerable()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync();

        string generated = await context.RegisterAsync(created.BatchId, "1.111.111");
        string pending = await context.RegisterAsync(created.BatchId, "2.222.222");
        string failed = await context.RegisterAsync(created.BatchId, "3.333.333");

        BatchOperationResult generatedResult = await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(created.BatchId, generated, PdfStatus.GENERADO, @"C:\pdfs\2026\11\2026-11-001\JUBILADO COMPLETO.pdf"));

        Assert.True(generatedResult.Succeeded, generatedResult.Detail);

        await UpdatePdfAsync(context, created.BatchId, failed, PdfStatus.FALLIDO);

        IReadOnlyList<BatchRecipient> regenerable =
            (await context.Recipients.ListRegenerablePdfAsync(created.BatchId)).Value!;

        Assert.Equal(new[] { failed, pending }.Order(StringComparer.Ordinal), regenerable.Select(recipient => recipient.Cedula));
        Assert.DoesNotContain(regenerable, recipient => recipient.Cedula == generated);
        Assert.False(context.Policy.CanRegeneratePdf(PdfStatus.GENERADO));
        Assert.True(context.Policy.CanRegeneratePdf(PdfStatus.PENDIENTE));
    }

    /// <summary>
    /// T1 conserva la regla que ya tenía la actualización del PDF y le suma el motivo: una ruta nula no borra la
    /// guardada, el motivo de un archivo que no se pudo generar queda registrado, y un PDF generado después
    /// limpia ese motivo para que un fallo corregido no siga leyéndose como el estado de hoy.
    /// </summary>
    [Fact]
    public async Task A_pdf_update_keeps_the_stored_path_and_records_or_clears_the_reason()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync();
        string cedula = await context.RegisterAsync(created.BatchId, "8.123.456");

        await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(created.BatchId, cedula, PdfStatus.GENERADO, @"C:\pdfs\2026\11\2026-11-001\JUBILADO COMPLETO.pdf"));

        BatchOperationResult failed = await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(
                created.BatchId,
                cedula,
                PdfStatus.FALLIDO,
                PdfPath: null,
                ErrorMessage: "La fila 5 no trae CUOTA MENSUAL"));

        Assert.True(failed.Succeeded, failed.Detail);

        BatchRecipient recipient = Assert.Single((await context.Recipients.ListAsync(created.BatchId)).Value!);

        Assert.Equal(PdfStatus.FALLIDO, recipient.PdfStatus);
        Assert.Equal(@"C:\pdfs\2026\11\2026-11-001\JUBILADO COMPLETO.pdf", recipient.PdfPath);
        Assert.Contains("CUOTA MENSUAL", recipient.LastErrorMessage!, StringComparison.Ordinal);

        await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(created.BatchId, cedula, PdfStatus.GENERADO, @"C:\pdfs\2026\11\2026-11-001\JUBILADO COMPLETO.pdf"));

        recipient = Assert.Single((await context.Recipients.ListAsync(created.BatchId)).Value!);

        Assert.Equal(PdfStatus.GENERADO, recipient.PdfStatus);
        Assert.Null(recipient.LastErrorMessage);
    }

    [Fact]
    public async Task Sending_requires_a_confirmation_from_the_sending_mechanism()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync();
        string cedula = await context.RegisterAsync(created.BatchId, "8.123.456");

        BatchOperationResult withoutConfirmation = await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.ENVIADO));

        Assert.Equal(BatchOutcome.ConfirmationRequired, withoutConfirmation.Outcome);
        Assert.Equal(
            SendStatus.PENDIENTE,
            Assert.Single((await context.Recipients.ListAsync(created.BatchId)).Value!).SendStatus);

        await MarkSentAsync(context, created.BatchId, cedula);

        BatchRecipient recipient = Assert.Single((await context.Recipients.ListAsync(created.BatchId)).Value!);
        Assert.Equal(SendStatus.ENVIADO, recipient.SendStatus);
        Assert.NotNull(recipient.ConfirmedAtUtc);
    }

    [Fact]
    public async Task Updating_a_recipient_that_is_not_in_the_batch_is_reported()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync();

        BatchOperationResult pdf = await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(created.BatchId, "9999999", PdfStatus.GENERADO));

        BatchOperationResult send = await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, "9999999", SendStatus.FALLIDO));

        Assert.Equal(BatchOutcome.RecipientNotFound, pdf.Outcome);
        Assert.Equal(BatchOutcome.RecipientNotFound, send.Outcome);
    }

    [Fact]
    public async Task Moving_to_ENVIANDO_records_the_start_and_finishing_records_the_elapsed_duration()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync();
        string cedula = await context.RegisterAsync(created.BatchId, "8123456");
        DateTime before = DateTime.UtcNow;

        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.ENVIANDO));

        BatchRecipient started = await ReadAsync(context, created.BatchId, cedula);

        Assert.Equal(SendStatus.ENVIANDO, started.SendStatus);
        Assert.NotNull(started.LastSendStartedAtUtc);
        Assert.InRange(started.LastSendStartedAtUtc!.Value, before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
        Assert.Null(started.LastSendDurationMs);

        DateTime knownStart = DateTime.UtcNow.AddMilliseconds(-1500);
        await SetStartedAsync(context, created.BatchId, cedula, knownStart);

        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.ENVIADO, DateTime.UtcNow));

        BatchRecipient finished = await ReadAsync(context, created.BatchId, cedula);

        Assert.Equal(SendStatus.ENVIADO, finished.SendStatus);
        Assert.Equal(knownStart, finished.LastSendStartedAtUtc);
        Assert.NotNull(finished.LastSendDurationMs);
        Assert.InRange(finished.LastSendDurationMs!.Value, 1300, 10_000);
    }

    [Fact]
    public async Task A_failed_attempt_records_duration_and_a_retry_replaces_the_previous_attempt()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync();
        string cedula = await context.RegisterAsync(created.BatchId, "8123456");

        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.ENVIANDO));
        DateTime firstStart = DateTime.UtcNow.AddMilliseconds(-1200);
        await SetStartedAsync(context, created.BatchId, cedula, firstStart);
        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(
                created.BatchId,
                cedula,
                SendStatus.FALLIDO,
                ErrorCode: "ENVIO_FALLIDO",
                ErrorMessage: "falló"));

        BatchRecipient failed = await ReadAsync(context, created.BatchId, cedula);

        Assert.Equal(SendStatus.FALLIDO, failed.SendStatus);
        Assert.Equal(firstStart, failed.LastSendStartedAtUtc);
        Assert.InRange(failed.LastSendDurationMs!.Value, 1000, 10_000);

        int firstDuration = failed.LastSendDurationMs.Value;

        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.ENVIANDO));

        BatchRecipient retrying = await ReadAsync(context, created.BatchId, cedula);

        Assert.Equal(SendStatus.ENVIANDO, retrying.SendStatus);
        Assert.NotNull(retrying.LastSendStartedAtUtc);
        Assert.NotEqual(firstStart, retrying.LastSendStartedAtUtc);
        Assert.Null(retrying.LastSendDurationMs);

        DateTime secondStart = DateTime.UtcNow.AddMilliseconds(-400);
        await SetStartedAsync(context, created.BatchId, cedula, secondStart);
        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.ENVIADO, DateTime.UtcNow));

        BatchRecipient sent = await ReadAsync(context, created.BatchId, cedula);

        Assert.Equal(SendStatus.ENVIADO, sent.SendStatus);
        Assert.Equal(secondStart, sent.LastSendStartedAtUtc);
        Assert.NotNull(sent.LastSendDurationMs);
        Assert.NotEqual(firstDuration, sent.LastSendDurationMs!.Value);
        Assert.InRange(sent.LastSendDurationMs.Value, 300, 10_000);
    }

    [Fact]
    public async Task Reverting_to_PENDIENTE_or_marking_INCIERTO_does_not_invent_a_duration()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync();
        string cedula = await context.RegisterAsync(created.BatchId, "8123456");

        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.ENVIANDO));
        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.PENDIENTE));

        BatchRecipient reverted = await ReadAsync(context, created.BatchId, cedula);

        Assert.Equal(SendStatus.PENDIENTE, reverted.SendStatus);
        Assert.Null(reverted.LastSendStartedAtUtc);
        Assert.Null(reverted.LastSendDurationMs);

        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.ENVIANDO));
        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(
                created.BatchId,
                cedula,
                SendStatus.INCIERTO,
                ErrorCode: "ENVIO_INTERRUMPIDO",
                ErrorMessage: "sin confirmación"));

        BatchRecipient uncertain = await ReadAsync(context, created.BatchId, cedula);

        Assert.Equal(SendStatus.INCIERTO, uncertain.SendStatus);
        Assert.NotNull(uncertain.LastSendStartedAtUtc);
        Assert.Null(uncertain.LastSendDurationMs);
    }

    private static async Task<BatchRecipient> ReadAsync(BatchTestContext context, int batchId, string cedula)
    {
        IReadOnlyList<BatchRecipient> recipients = (await context.Recipients.ListAsync(batchId)).Value!;

        return Assert.Single(recipients, recipient => recipient.Cedula == cedula);
    }

    private static async Task SetStartedAsync(BatchTestContext context, int batchId, string cedula, DateTime startedUtc)
    {
        using AppDbContext db = context.Database.CreateContext();
        BatchRecipient recipient = await db.BatchRecipients.SingleAsync(
            row => row.BatchId == batchId && row.Cedula == cedula);
        recipient.LastSendStartedAtUtc = startedUtc;
        await db.SaveChangesAsync();
    }

    private static Task MarkSentAsync(BatchTestContext context, int batchId, string cedula) =>
        context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(batchId, cedula, SendStatus.ENVIADO, DateTime.UtcNow));

    private static Task<BatchOperationResult> MarkAsync(
        BatchTestContext context,
        int batchId,
        string cedula,
        SendStatus status) =>
        context.Recipients.UpdateSendStatusAsync(new RecipientSendUpdate(batchId, cedula, status));

    private static Task<BatchOperationResult> UpdatePdfAsync(
        BatchTestContext context,
        int batchId,
        string cedula,
        PdfStatus status) =>
        context.Recipients.UpdatePdfStatusAsync(new RecipientPdfUpdate(batchId, cedula, status));
}
