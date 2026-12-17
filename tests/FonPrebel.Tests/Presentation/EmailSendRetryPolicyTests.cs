using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.ViewModels.History;
using FonPrebel.Tests.Batches;
using FonPrebel.Tests.Outlook;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// S114, S115 y S116 (spec 0.42): política de reintento con INCIERTO, validación del correo del destinatario,
/// omisión con motivo sin contar como fallo, y conteo de intentos de envío.
/// </summary>
public sealed class EmailSendRetryPolicyTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

    [Fact]
    public void Resendable_statuses_include_INCIERTO_along_with_PENDIENTE_and_FALLIDO_but_never_ENVIADO()
    {
        RecipientProcessingPolicy policy = new();

        Assert.Contains(SendStatus.PENDIENTE, RecipientProcessingPolicy.ResendableStatuses);
        Assert.Contains(SendStatus.FALLIDO, RecipientProcessingPolicy.ResendableStatuses);
        Assert.Contains(SendStatus.INCIERTO, RecipientProcessingPolicy.ResendableStatuses);
        Assert.DoesNotContain(SendStatus.ENVIADO, RecipientProcessingPolicy.ResendableStatuses);
        Assert.True(policy.CanResend(SendStatus.INCIERTO));
        Assert.True(policy.CanResend(SendStatus.FALLIDO));
        Assert.False(policy.CanResend(SendStatus.ENVIADO));
        Assert.False(policy.IsReportedAsSent(SendStatus.INCIERTO));
    }

    [Fact]
    public void Email_validation_uses_the_same_MailAddress_exact_match_criterion_as_the_email_card()
    {
        Assert.False(RecipientProcessingPolicy.IsDeliverableEmail(null));
        Assert.False(RecipientProcessingPolicy.IsDeliverableEmail("   "));
        Assert.False(RecipientProcessingPolicy.IsDeliverableEmail("no-es-correo"));
        Assert.False(RecipientProcessingPolicy.IsDeliverableEmail("Nombre <uno@ejemplo.test>"));
        Assert.True(RecipientProcessingPolicy.IsDeliverableEmail("uno@ejemplo.test"));
        Assert.True(RecipientProcessingPolicy.IsDeliverableEmail("  uno@ejemplo.test  "));
    }

    [Fact]
    public async Task Register_trims_a_valid_email_and_marks_an_invalid_one_with_its_reason()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync();

        string valid = await context.RegisterAsync(created.BatchId, "1.111.111", "  uno@ejemplo.test  ");
        string invalid = await context.RegisterAsync(created.BatchId, "2.222.222", "no-es-correo");
        string missing = await context.RegisterAsync(created.BatchId, "3.333.333", null);

        IReadOnlyList<BatchRecipient> recipients = (await context.Recipients.ListAsync(created.BatchId)).Value!;
        BatchRecipient validRow = Assert.Single(recipients, row => row.Cedula == valid);
        BatchRecipient invalidRow = Assert.Single(recipients, row => row.Cedula == invalid);
        BatchRecipient missingRow = Assert.Single(recipients, row => row.Cedula == missing);

        Assert.Equal("uno@ejemplo.test", validRow.Email);
        Assert.Null(validRow.LastErrorMessage);
        Assert.Equal("no-es-correo", invalidRow.Email);
        Assert.Equal(RecipientProcessingPolicy.InvalidEmailReason, invalidRow.LastErrorMessage);
        Assert.Null(missingRow.Email);

        // El motivo del correo inválido sigue en la base después de actualizar el PDF (S115).
        BatchOperationResult pdf = await context.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(created.BatchId, invalid, PdfStatus.GENERADO, @"C:\pdfs\CORREO.pdf"));

        Assert.True(pdf.Succeeded, pdf.Detail);
        Assert.Equal(
            RecipientProcessingPolicy.InvalidEmailReason,
            Assert.Single((await context.Recipients.ListAsync(created.BatchId)).Value!, row => row.Cedula == invalid)
                .LastErrorMessage);
    }

    [Fact]
    public async Task Send_attempt_count_increments_only_when_a_send_attempt_starts()
    {
        using BatchTestContext context = new();
        BatchCreated created = await context.CreateAsync();
        string cedula = await context.RegisterAsync(created.BatchId, "8.123.456");

        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.ENVIANDO));
        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.FALLIDO, ErrorMessage: "falló"));

        BatchRecipient first = await ReadAsync(context, created.BatchId, cedula);

        Assert.Equal(SendStatus.FALLIDO, first.SendStatus);
        Assert.Equal(1, first.SendAttemptCount);

        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.ENVIANDO));
        await context.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(created.BatchId, cedula, SendStatus.ENVIADO, DateTime.UtcNow));

        BatchRecipient second = await ReadAsync(context, created.BatchId, cedula);

        Assert.Equal(SendStatus.ENVIADO, second.SendStatus);
        Assert.Equal(2, second.SendAttemptCount);
    }

    [Fact]
    public async Task Retry_takes_FALLIDO_and_INCIERTO_and_never_ENVIADO_or_omitted()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "enviado@ejemplo.test", SendStatus: SendStatus.ENVIADO),
            new RecipientSeed("1002", "fallido@ejemplo.test", SendStatus: SendStatus.FALLIDO),
            new RecipientSeed("1003", "incierto@ejemplo.test", SendStatus: SendStatus.INCIERTO),
            new RecipientSeed("1004", "pendiente@ejemplo.test", SendStatus: SendStatus.PENDIENTE),
            new RecipientSeed("1005", "no-es-correo", SendStatus: SendStatus.FALLIDO),
            new RecipientSeed("1006", null, SendStatus: SendStatus.INCIERTO));

        DateTime? confirmedBefore = (await fixture.ReadRecipientAsync(batchId, "1001")).ConfirmedAtUtc;

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-101", "NOVIEMBRE 2026", RetryFailed: true));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(2, result.Sent);
        Assert.Equal(0, result.Failed);
        Assert.Equal(2, result.Available);
        Assert.Equal(0, result.Skipped);
        Assert.Equal(
            ["fallido@ejemplo.test", "incierto@ejemplo.test"],
            fixture.Browser.SentMessages.Select(message => message.To).ToArray());

        BatchRecipient confirmed = await fixture.ReadRecipientAsync(batchId, "1001");
        BatchRecipient pending = await fixture.ReadRecipientAsync(batchId, "1004");
        BatchRecipient invalid = await fixture.ReadRecipientAsync(batchId, "1005");
        BatchRecipient missing = await fixture.ReadRecipientAsync(batchId, "1006");

        Assert.Equal(SendStatus.ENVIADO, confirmed.SendStatus);
        Assert.Equal(confirmedBefore, confirmed.ConfirmedAtUtc);
        Assert.Equal(SendStatus.PENDIENTE, pending.SendStatus);
        Assert.Equal(SendStatus.FALLIDO, invalid.SendStatus);
        Assert.Equal(SendStatus.INCIERTO, missing.SendStatus);
        Assert.Equal(SendStatus.ENVIADO, (await fixture.ReadRecipientAsync(batchId, "1002")).SendStatus);
        Assert.Equal(SendStatus.ENVIADO, (await fixture.ReadRecipientAsync(batchId, "1003")).SendStatus);
    }

    [Fact]
    public async Task Retried_INCIERTO_that_stays_uncertain_is_recorded_as_INCIERTO_never_ENVIADO()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "incierto@ejemplo.test", SendStatus: SendStatus.INCIERTO));

        Assert.True((await fixture.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(
                batchId,
                "1001",
                SendStatus.INCIERTO,
                ErrorCode: "CORRIDA_ANTERIOR",
                ErrorMessage: "quedó a medias en una corrida anterior"))).Succeeded);

        fixture.Session.Enqueue(FakeOutlookSessionService.ActiveResult, FakeOutlookSessionService.FailedResult);
        fixture.Browser.EnqueueSend(OutlookSendResult.SessionExpired());

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-102", RetryFailed: true));

        Assert.Equal(EmailSendRunOutcome.StoppedBySession, result.Outcome);
        Assert.Equal(0, result.Sent);

        BatchRecipient uncertain = await fixture.ReadRecipientAsync(batchId, "1001");

        Assert.Equal(SendStatus.INCIERTO, uncertain.SendStatus);
        Assert.Null(uncertain.ConfirmedAtUtc);
        Assert.Equal("quedó a medias en una corrida anterior", uncertain.LastErrorMessage);
        Assert.Equal(1, uncertain.SendAttemptCount);
    }

    [Fact]
    public async Task Missing_or_invalid_email_is_omitted_with_reason_without_counting_as_failure()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "  uno@ejemplo.test  "),
            new RecipientSeed("1002", "no-es-correo"),
            new RecipientSeed("1003", null),
            new RecipientSeed("1004", "   "));

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-103"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Equal(0, result.Failed);
        Assert.Equal(3, result.Skipped);
        Assert.Equal(1, result.Available);
        Assert.Equal("uno@ejemplo.test", Assert.Single(fixture.Browser.SentMessages).To);

        BatchRecipient invalid = await fixture.ReadRecipientAsync(batchId, "1002");
        BatchRecipient missing = await fixture.ReadRecipientAsync(batchId, "1003");

        Assert.Equal(SendStatus.PENDIENTE, invalid.SendStatus);
        Assert.Null(invalid.ConfirmedAtUtc);
        Assert.Equal(RecipientProcessingPolicy.InvalidEmailReason, invalid.LastErrorMessage);
        Assert.Equal(SendStatus.PENDIENTE, missing.SendStatus);
        Assert.Null(missing.ConfirmedAtUtc);
        Assert.Null(missing.LastErrorMessage);
        Assert.Empty(fixture.ErrorLogLines());

        string log = string.Join('\n', fixture.ExecutionLogLines());
        Assert.Contains("correo no válido", log, StringComparison.Ordinal);
        Assert.Contains("sin correo registrado", log, StringComparison.Ordinal);

        EmailProgressRow invalidRow = EmailProgressRow.From(invalid);
        EmailProgressRow missingRow = EmailProgressRow.From(missing);

        Assert.Equal("Omitido: correo no válido", invalidRow.StatusLabel);
        Assert.Equal(RecipientProcessingPolicy.InvalidEmailDetail, invalidRow.Detail);
        Assert.Equal("Omitido: sin correo", missingRow.StatusLabel);

        HistoryRecipientRow history = HistoryRecipientRow.From(new BatchHistoryRecipient(
            invalid.Cedula,
            invalid.FullName,
            invalid.Email,
            invalid.PdfStatus,
            invalid.SendStatus,
            invalid.LastErrorMessage));

        Assert.Equal("Omitido: correo no válido", history.StatusLabel);
        Assert.Equal(RecipientProcessingPolicy.InvalidEmailDetail, history.Reason);
    }

    [Fact]
    public async Task A_failed_send_and_its_retry_leave_two_attempts_recorded()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(new RecipientSeed("1001", "uno@ejemplo.test"));
        fixture.Browser.SendHandler = _ => OutlookSendResult.Failed("Outlook rechazó");

        await fixture.Service.SendBatchAsync(new EmailSendRequest(batchId, "2026-11-104"));
        Assert.Equal(1, (await fixture.ReadRecipientAsync(batchId, "1001")).SendAttemptCount);

        await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-104", "NOVIEMBRE 2026", RetryFailed: true));

        Assert.Equal(2, (await fixture.ReadRecipientAsync(batchId, "1001")).SendAttemptCount);
    }

    private static async Task<BatchRecipient> ReadAsync(BatchTestContext context, int batchId, string cedula)
    {
        IReadOnlyList<BatchRecipient> recipients = (await context.Recipients.ListAsync(batchId)).Value!;

        return Assert.Single(recipients, recipient => recipient.Cedula == cedula);
    }
}
