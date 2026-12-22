using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// T13 y §2.30 r7-r13 (spec 0.31, S67): la tanda de envío de la fase 4 sobre una base SQLite real, con el
/// navegador y la sesión doblados. Cada destinatario queda en la base en el momento; un fallo no frena la tanda;
/// sin correo no se envía nada; al reanudar no se reenvía lo confirmado y la sesión vencida se reintenta y
/// detiene el lote reanudable.
/// </summary>
public sealed class EmailSendingServiceTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

    [Fact]
    public async Task Sending_records_ENVIANDO_during_the_send_and_ENVIADO_with_ConfirmedAtUtc_after()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        const string cedula = "8123456";
        const string email = "jubilado@ejemplo.test";
        int batchId = await fixture.CreateBatchAsync(new RecipientSeed(cedula, email));

        SendStatus? duringSend = null;
        fixture.Browser.OnSend = _ => duringSend = fixture.ReadRecipient(batchId, cedula).SendStatus;
        DateTime before = DateTime.UtcNow;

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-001", "NOVIEMBRE 2026"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Equal(0, result.Failed);
        Assert.Equal(1, fixture.Session.EnsureCalls);
        // S102: el envío pide la sesión en modo envío y abre el navegador del lote en segundo plano.
        Assert.Equal(OutlookSessionMode.Send, fixture.Session.LastMode);
        Assert.Equal(1, fixture.Browser.OpenedHeadlessCount);
        Assert.Equal(0, fixture.Browser.OpenedVisibleCount);

        // §2.30 r9: antes de enviar estaba ENVIANDO; al terminar, ENVIADO con su confirmación.
        Assert.Equal(SendStatus.ENVIANDO, duringSend);

        BatchRecipient stored = await fixture.ReadRecipientAsync(batchId, cedula);

        Assert.Equal(SendStatus.ENVIADO, stored.SendStatus);
        Assert.NotNull(stored.ConfirmedAtUtc);
        Assert.InRange(stored.ConfirmedAtUtc!.Value, before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
        Assert.Null(stored.LastErrorMessage);

        // §2.30 r7: un correo por jubilado, con su destinatario, asunto, cuerpo y el PDF adjunto.
        OutlookEmailMessage message = Assert.Single(fixture.Browser.SentMessages);
        Assert.Equal(email, message.To);
        // S79/T27: asunto con el mes y el año de la pestaña de la PLANILLA y el nombre del jubilado; cuerpo del
        // analista con ese mismo mes y año.
        Assert.Equal("Cuenta de cobro NOVIEMBRE AÑO 2026_JUBILADO 8123456", message.Subject);
        Assert.Contains("correspondiente al mes de NOVIEMBRE de 2026", message.Body, StringComparison.Ordinal);
        Assert.Contains("Adjunto encontrará la cuenta de cobro", message.Body, StringComparison.Ordinal);
        Assert.EndsWith("Cordialmente;", message.Body, StringComparison.Ordinal);
        Assert.EndsWith("Jubilado " + cedula + ".pdf", message.AttachmentPath, StringComparison.Ordinal);

        string log = Join(fixture.ExecutionLogLines());
        Assert.Contains($"Correo a {cedula}: enviado", log, StringComparison.Ordinal);
        // S145: la bitácora nombra al destinatario por su cédula y nunca escribe su dirección de correo.
        Assert.DoesNotContain(email, log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
        Assert.Empty(fixture.ErrorLogLines());
    }

    [Fact]
    public async Task A_failed_recipient_is_FALLIDO_with_reason_and_the_batch_continues()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "uno@ejemplo.test"),
            new RecipientSeed("1002", "dos@ejemplo.test"),
            new RecipientSeed("1003", "tres@ejemplo.test"));

        fixture.Browser.EnqueueSend(
            OutlookSendResult.Sent,
            OutlookSendResult.Failed("Outlook rechazó al destinatario"),
            OutlookSendResult.Sent);

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-002"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(2, result.Sent);
        Assert.Equal(1, result.Failed);
        Assert.Equal(3, fixture.Browser.SendCalls);

        BatchRecipient failed = await fixture.ReadRecipientAsync(batchId, "1002");

        Assert.Equal(SendStatus.FALLIDO, failed.SendStatus);
        Assert.Contains("Outlook rechazó al destinatario", failed.LastErrorMessage!, StringComparison.Ordinal);
        Assert.Null(failed.ConfirmedAtUtc);
        Assert.Equal(SendStatus.ENVIADO, (await fixture.ReadRecipientAsync(batchId, "1001")).SendStatus);
        Assert.Equal(SendStatus.ENVIADO, (await fixture.ReadRecipientAsync(batchId, "1003")).SendStatus);

        // §2.30 r15: cada correo deja su línea; el fallo dice por qué.
        string log = Join(fixture.ExecutionLogLines());
        Assert.Contains("Correo a 1002: falló: Outlook rechazó al destinatario", log, StringComparison.Ordinal);
        Assert.Contains("Correo a 1003: enviado", log, StringComparison.Ordinal);
        // S145: ninguna dirección de correo del lote se escribe en la bitácora.
        Assert.DoesNotContain("dos@ejemplo.test", log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tres@ejemplo.test", log, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_exception_during_a_send_goes_to_the_error_log_and_the_next_one_still_goes_out()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "uno@ejemplo.test"),
            new RecipientSeed("1002", "dos@ejemplo.test"));

        const string thrown = "el navegador se cerró a mitad del envío";

        fixture.Browser.SendHandler = message =>
            message.To == "uno@ejemplo.test"
                ? throw new InvalidOperationException(thrown)
                : OutlookSendResult.Sent;

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-003"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Equal(1, result.Failed);

        BatchRecipient failed = await fixture.ReadRecipientAsync(batchId, "1001");

        Assert.Equal(SendStatus.FALLIDO, failed.SendStatus);

        // B3 (verificador independiente): el motivo guardado es el seguro y estable; el texto de la excepción que
        // lanza el navegador no se guarda ni se escribe en ninguna bitácora.
        Assert.Equal(EmailSendText.SendFailureReason, failed.LastErrorMessage);
        Assert.Equal(SendStatus.ENVIADO, (await fixture.ReadRecipientAsync(batchId, "1002")).SendStatus);

        string errors = Join(fixture.ErrorLogLines());

        Assert.Contains(EmailSendText.SendFailureReason, errors, StringComparison.Ordinal);
        Assert.Contains(nameof(InvalidOperationException), errors, StringComparison.Ordinal);
        Assert.DoesNotContain(thrown, errors, StringComparison.Ordinal);
        Assert.DoesNotContain(thrown, Join(fixture.ExecutionLogLines()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_an_active_email_nothing_is_sent_and_the_result_is_NotConfigured()
    {
        using EmailSendingFixture fixture = new();
        int batchId = await fixture.CreateBatchAsync(new RecipientSeed("1001", "uno@ejemplo.test"));

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-004"));

        Assert.Equal(EmailSendRunOutcome.NotConfigured, result.Outcome);
        Assert.Equal(EmailSendText.NotConfiguredLegend, result.Message);
        Assert.Equal(0, result.Sent);
        Assert.Equal(0, fixture.Session.EnsureCalls);
        Assert.Equal(0, fixture.Browsers.Created);
        Assert.Equal(0, fixture.Browser.SendCalls);
        Assert.Equal(SendStatus.PENDIENTE, (await fixture.ReadRecipientAsync(batchId, "1001")).SendStatus);

        Assert.Contains(EmailSendText.NotConfiguredLegend, Join(fixture.ExecutionLogLines()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_recipient_without_email_is_not_sent_and_its_skip_is_logged()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", null),
            new RecipientSeed("1002", "dos@ejemplo.test"));

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-005"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(1, result.Available);
        Assert.Equal(1, fixture.Browser.SendCalls);
        Assert.Equal("dos@ejemplo.test", Assert.Single(fixture.Browser.SentMessages).To);
        Assert.Equal(SendStatus.PENDIENTE, (await fixture.ReadRecipientAsync(batchId, "1001")).SendStatus);

        Assert.Contains("sin correo", Join(fixture.ExecutionLogLines()), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task On_resume_confirmed_is_not_resent_and_a_previous_ENVIANDO_ends_INCIERTO_without_resending()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "enviado@ejemplo.test", SendStatus: SendStatus.ENVIADO),
            new RecipientSeed("1002", "enviando@ejemplo.test", SendStatus: SendStatus.ENVIANDO),
            new RecipientSeed("1003", "incierto@ejemplo.test", SendStatus: SendStatus.INCIERTO),
            new RecipientSeed("1004", "fallido@ejemplo.test", SendStatus: SendStatus.FALLIDO),
            new RecipientSeed("1005", "pendiente@ejemplo.test"));

        BatchRecipient sentBefore = await fixture.ReadRecipientAsync(batchId, "1001");

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-006"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Equal(1, fixture.Browser.SendCalls);
        Assert.Equal("pendiente@ejemplo.test", Assert.Single(fixture.Browser.SentMessages).To);

        BatchRecipient confirmed = await fixture.ReadRecipientAsync(batchId, "1001");
        BatchRecipient halfway = await fixture.ReadRecipientAsync(batchId, "1002");
        BatchRecipient uncertain = await fixture.ReadRecipientAsync(batchId, "1003");
        BatchRecipient failed = await fixture.ReadRecipientAsync(batchId, "1004");
        BatchRecipient pending = await fixture.ReadRecipientAsync(batchId, "1005");

        Assert.Equal(SendStatus.ENVIADO, confirmed.SendStatus);
        Assert.Equal(sentBefore.ConfirmedAtUtc, confirmed.ConfirmedAtUtc);

        // §2.30 r9 y r15: lo que quedó a medias de una corrida anterior se marca incierto y no se reenvía solo.
        Assert.Equal(SendStatus.INCIERTO, halfway.SendStatus);
        Assert.Equal(EmailSendText.HalfwayReason, halfway.LastErrorMessage);
        Assert.Equal(SendStatus.INCIERTO, uncertain.SendStatus);
        Assert.Equal(EmailSendText.HalfwayReason, uncertain.LastErrorMessage);

        Assert.Equal(SendStatus.FALLIDO, failed.SendStatus);
        Assert.Equal(SendStatus.ENVIADO, pending.SendStatus);
        Assert.NotNull(pending.ConfirmedAtUtc);
    }

    [Fact]
    public async Task A_session_expired_that_recovers_continues_from_the_first_pending_recipient()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "uno@ejemplo.test"),
            new RecipientSeed("1002", "dos@ejemplo.test"),
            new RecipientSeed("1003", "tres@ejemplo.test"));

        fixture.Session.Enqueue(FakeOutlookSessionService.ActiveResult, FakeOutlookSessionService.ActiveResult);
        fixture.Browser.EnqueueSend(
            OutlookSendResult.Sent,
            OutlookSendResult.SessionExpired(),
            OutlookSendResult.Sent,
            OutlookSendResult.Sent);

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-007"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(3, result.Sent);
        Assert.Equal(0, result.Failed);
        Assert.Equal(2, fixture.Session.EnsureCalls);
        Assert.Equal(4, fixture.Browser.SendCalls);
        // S102: tras reautenticar, el navegador también se reabre en segundo plano y sin ventana visible.
        Assert.Equal(2, fixture.Browser.OpenedHeadlessCount);
        Assert.Equal(0, fixture.Browser.OpenedVisibleCount);
        Assert.All(fixture.Session.Modes, mode => Assert.Equal(OutlookSessionMode.Send, mode));

        // §2.30 r11: al recuperarse la sesión, la tanda sigue desde el primer pendiente, que es el que se cortó.
        Assert.Equal(
            ["uno@ejemplo.test", "dos@ejemplo.test", "dos@ejemplo.test", "tres@ejemplo.test"],
            fixture.Browser.SentMessages.Select(message => message.To).ToArray());

        foreach (string cedula in new[] { "1001", "1002", "1003" })
        {
            BatchRecipient recipient = await fixture.ReadRecipientAsync(batchId, cedula);
            Assert.Equal(SendStatus.ENVIADO, recipient.SendStatus);
            Assert.NotNull(recipient.ConfirmedAtUtc);
        }
    }

    [Fact]
    public async Task A_session_that_does_not_recover_stops_the_batch_and_leaves_the_rest_pending()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "uno@ejemplo.test"),
            new RecipientSeed("1002", "dos@ejemplo.test"),
            new RecipientSeed("1003", "tres@ejemplo.test"));

        fixture.Session.Enqueue(FakeOutlookSessionService.ActiveResult, FakeOutlookSessionService.FailedResult);
        fixture.Browser.EnqueueSend(OutlookSendResult.Sent, OutlookSendResult.SessionExpired());

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-008"));

        Assert.Equal(EmailSendRunOutcome.StoppedBySession, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Equal(2, result.Pending);
        Assert.Equal(2, fixture.Session.EnsureCalls);
        Assert.Equal(2, fixture.Browser.SendCalls);

        BatchRecipient sent = await fixture.ReadRecipientAsync(batchId, "1001");
        BatchRecipient cut = await fixture.ReadRecipientAsync(batchId, "1002");
        BatchRecipient rest = await fixture.ReadRecipientAsync(batchId, "1003");

        Assert.Equal(SendStatus.ENVIADO, sent.SendStatus);
        Assert.NotNull(sent.ConfirmedAtUtc);
        Assert.Equal(SendStatus.PENDIENTE, cut.SendStatus);
        Assert.Equal(SendStatus.PENDIENTE, rest.SendStatus);

        string log = Join(fixture.ExecutionLogLines());
        Assert.Contains("2026-11-008", log, StringComparison.Ordinal);
        Assert.Contains("detenido", log, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("dos intentos", log, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("pendientes: 2", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_between_emails_stops_the_batch_without_sending_the_next_one()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "uno@ejemplo.test"),
            new RecipientSeed("1002", "dos@ejemplo.test"));

        List<string> events = [];
        fixture.Browser.OnSend = message => events.Add("send:" + message.To);
        EmailBatchCheckpoint checkpoint = (processed, total) =>
        {
            events.Add($"checkpoint:{processed}/{total}");
            return Task.FromResult(processed >= 1);
        };

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-009"),
            checkpoint);

        Assert.Equal(EmailSendRunOutcome.Cancelled, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Equal(1, result.Pending);
        Assert.Equal(1, fixture.Browser.SendCalls);
        Assert.Equal(SendStatus.ENVIADO, (await fixture.ReadRecipientAsync(batchId, "1001")).SendStatus);
        Assert.Equal(SendStatus.PENDIENTE, (await fixture.ReadRecipientAsync(batchId, "1002")).SendStatus);

        // §2.30 r12: el punto de control corre entre un correo y el siguiente, nunca a mitad de un envío.
        Assert.Equal(["send:uno@ejemplo.test", "checkpoint:1/2"], events);
    }

    [Fact]
    public async Task Sending_records_the_start_and_duration_of_sent_and_failed_attempts()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "uno@ejemplo.test"),
            new RecipientSeed("1002", "dos@ejemplo.test"));

        Dictionary<string, (DateTime? Started, int? Duration)> during = new();
        fixture.Browser.OnSend = message =>
        {
            string cedula = message.To == "uno@ejemplo.test" ? "1001" : "1002";
            BatchRecipient row = fixture.ReadRecipient(batchId, cedula);
            during[cedula] = (row.LastSendStartedAtUtc, row.LastSendDurationMs);
        };
        fixture.Browser.EnqueueSend(OutlookSendResult.Sent, OutlookSendResult.Failed("Outlook rechazó"));

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-010"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Equal(1, result.Failed);

        foreach (string cedula in new[] { "1001", "1002" })
        {
            Assert.NotNull(during[cedula].Started);
            Assert.Null(during[cedula].Duration);

            BatchRecipient stored = await fixture.ReadRecipientAsync(batchId, cedula);

            Assert.Equal(during[cedula].Started, stored.LastSendStartedAtUtc);
            Assert.NotNull(stored.LastSendDurationMs);
            Assert.InRange(stored.LastSendDurationMs!.Value, 0, 60_000);
        }

        Assert.Equal(SendStatus.ENVIADO, (await fixture.ReadRecipientAsync(batchId, "1001")).SendStatus);
        Assert.Equal(SendStatus.FALLIDO, (await fixture.ReadRecipientAsync(batchId, "1002")).SendStatus);
    }

    private static string Join(string[] lines) => string.Join('\n', lines);
}
