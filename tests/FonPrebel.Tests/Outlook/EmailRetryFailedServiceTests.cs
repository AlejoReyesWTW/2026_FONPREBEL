using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S86 (§2.28 r2 y §2.30): la opción <c>RetryFailed</c> del servicio de envío hace una tanda nueva sólo con los
/// destinatarios FALLIDO que tienen PDF generado y correo. Los ENVIADO no se reenvían, los omitidos no entran y
/// el reintento conserva el mismo flujo de estados, sesión y bitácora que la tanda normal.
/// </summary>
public sealed class EmailRetryFailedServiceTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

    [Fact]
    public async Task Retry_failed_only_sends_FALLIDO_with_pdf_and_email_and_respects_omitted()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "enviado@ejemplo.test", SendStatus: SendStatus.ENVIADO),
            new RecipientSeed("1002", "fallido@ejemplo.test", SendStatus: SendStatus.FALLIDO),
            new RecipientSeed(
                "1003",
                "sinpdf@ejemplo.test",
                PdfStatus.FALLIDO,
                SendStatus: SendStatus.FALLIDO),
            new RecipientSeed("1004", null, SendStatus: SendStatus.FALLIDO),
            new RecipientSeed("1005", "pendiente@ejemplo.test", SendStatus: SendStatus.PENDIENTE));

        DateTime? confirmedBefore = (await fixture.ReadRecipientAsync(batchId, "1001")).ConfirmedAtUtc;

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-010", "NOVIEMBRE 2026", RetryFailed: true));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Equal(0, result.Failed);
        Assert.Equal(1, result.Available);
        Assert.Equal(0, result.Skipped);
        Assert.Equal(1, fixture.Browser.SendCalls);
        Assert.Equal("fallido@ejemplo.test", Assert.Single(fixture.Browser.SentMessages).To);

        BatchRecipient confirmed = await fixture.ReadRecipientAsync(batchId, "1001");
        BatchRecipient retried = await fixture.ReadRecipientAsync(batchId, "1002");
        BatchRecipient withoutPdf = await fixture.ReadRecipientAsync(batchId, "1003");
        BatchRecipient withoutEmail = await fixture.ReadRecipientAsync(batchId, "1004");
        BatchRecipient pending = await fixture.ReadRecipientAsync(batchId, "1005");

        Assert.Equal(SendStatus.ENVIADO, confirmed.SendStatus);
        Assert.Equal(confirmedBefore, confirmed.ConfirmedAtUtc);
        Assert.Equal(SendStatus.ENVIADO, retried.SendStatus);
        Assert.NotNull(retried.ConfirmedAtUtc);
        Assert.Equal(SendStatus.FALLIDO, withoutPdf.SendStatus);
        Assert.Equal(SendStatus.FALLIDO, withoutEmail.SendStatus);
        Assert.Equal(SendStatus.PENDIENTE, pending.SendStatus);

        Assert.Contains(
            "Correo a fallido@ejemplo.test: enviado",
            string.Join('\n', fixture.ExecutionLogLines()),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_retry_that_fails_again_keeps_FALLIDO_with_the_new_reason()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "fallido@ejemplo.test", SendStatus: SendStatus.FALLIDO));

        BatchOperationResult previous = await fixture.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(
                batchId,
                "1001",
                SendStatus.FALLIDO,
                ErrorCode: "ENVIO_FALLIDO",
                ErrorMessage: "Motivo viejo"));

        Assert.True(previous.Succeeded, previous.Detail);

        fixture.Browser.SendHandler = _ => OutlookSendResult.Failed("Motivo nuevo");

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-011", RetryFailed: true));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(0, result.Sent);
        Assert.Equal(1, result.Failed);
        Assert.Equal(1, fixture.Browser.SendCalls);

        BatchRecipient failed = await fixture.ReadRecipientAsync(batchId, "1001");

        Assert.Equal(SendStatus.FALLIDO, failed.SendStatus);
        Assert.Contains("Motivo nuevo", failed.LastErrorMessage!, StringComparison.Ordinal);
        Assert.DoesNotContain("Motivo viejo", failed.LastErrorMessage!, StringComparison.Ordinal);
        Assert.Null(failed.ConfirmedAtUtc);
    }

    [Fact]
    public async Task A_retry_session_expired_that_recovers_continues_with_the_remaining_failed()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "uno@ejemplo.test", SendStatus: SendStatus.FALLIDO),
            new RecipientSeed("1002", "dos@ejemplo.test", SendStatus: SendStatus.FALLIDO));

        fixture.Session.Enqueue(FakeOutlookSessionService.ActiveResult, FakeOutlookSessionService.ActiveResult);
        fixture.Browser.EnqueueSend(
            OutlookSendResult.Sent,
            OutlookSendResult.SessionExpired(),
            OutlookSendResult.Sent);

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-012", RetryFailed: true));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(2, result.Sent);
        Assert.Equal(0, result.Failed);
        Assert.Equal(2, fixture.Session.EnsureCalls);
        Assert.Equal(3, fixture.Browser.SendCalls);
        Assert.Equal(
            ["uno@ejemplo.test", "dos@ejemplo.test", "dos@ejemplo.test"],
            fixture.Browser.SentMessages.Select(message => message.To).ToArray());

        foreach (string cedula in new[] { "1001", "1002" })
        {
            BatchRecipient recipient = await fixture.ReadRecipientAsync(batchId, cedula);

            Assert.Equal(SendStatus.ENVIADO, recipient.SendStatus);
            Assert.NotNull(recipient.ConfirmedAtUtc);
        }
    }
}
