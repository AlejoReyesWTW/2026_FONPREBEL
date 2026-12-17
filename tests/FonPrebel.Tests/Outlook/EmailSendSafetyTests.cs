using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// Correcciones del verificador independiente sobre el correo (S67, spec 0.31): lo que el motor de envío escribe
/// en las bitácoras y en la base no arrastra el contenido del correo ni el texto de una excepción (B3), un
/// destinatario FALLIDO deja su línea de error en <c>errores.log</c> (B4) y la reautenticación cierra el navegador
/// que tiene el perfil de Edge abierto antes de pedir la sesión de nuevo (B6).
/// </summary>
public sealed class EmailSendSafetyTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";

    /// <summary>Fragmento del cuerpo provisional: no puede aparecer en ninguna bitácora ni en la base.</summary>
    private const string BodyFragment = "Adjunto encontrará la cuenta de cobro";

    [Fact]
    public async Task A_browser_exception_carrying_the_body_leaves_no_content_in_the_logs_or_the_database()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(new RecipientSeed("1001", "uno@ejemplo.test"));

        const string failure = "el navegador no pudo escribir el cuerpo";
        string body = EmailSendText.Body(new EmailSendPeriod("NOVIEMBRE", 2026));

        fixture.Browser.SendHandler = _ => throw new InvalidOperationException($"{failure}: {body}");

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-101", "NOVIEMBRE 2026"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Failed);

        // B3: el motivo guardado es seguro y estable, sin el texto de la excepción ni el cuerpo del correo.
        BatchRecipient failed = await fixture.ReadRecipientAsync(batchId, "1001");

        Assert.Equal(SendStatus.FALLIDO, failed.SendStatus);
        Assert.Equal(EmailSendText.SendFailureReason, failed.LastErrorMessage);

        string execution = Join(fixture.ExecutionLogLines());
        string errors = Join(fixture.ErrorLogLines());
        string inconsistencies = Join(fixture.InconsistencyLogLines());

        foreach (string log in new[] { execution, errors, inconsistencies })
        {
            Assert.DoesNotContain(failure, log, StringComparison.Ordinal);
            Assert.DoesNotContain(BodyFragment, log, StringComparison.Ordinal);
            Assert.DoesNotContain(
                EmailSendText.Subject(new EmailSendPeriod("NOVIEMBRE", 2026), "Jubilado 1001"),
                log,
                StringComparison.Ordinal);
            Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
        }

        // El motivo seguro queda en la bitácora de errores con el tipo de la excepción, que no es secreto.
        Assert.Contains(EmailSendText.SendFailureReason, errors, StringComparison.Ordinal);
        Assert.Contains(nameof(InvalidOperationException), errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_recipient_that_ends_FALLIDO_leaves_its_reason_in_the_error_log()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(new RecipientSeed("1001", "uno@ejemplo.test"));
        fixture.Browser.EnqueueSend(OutlookSendResult.Failed("Outlook rechazó al destinatario"));

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-102"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Failed);

        // B4: el fallo del destinatario queda en errores.log a nivel ERROR, además de la línea de ejecución.
        string errors = Join(fixture.ErrorLogLines());

        Assert.Contains("| ERROR |", errors, StringComparison.Ordinal);
        Assert.Contains("falló: Outlook rechazó al destinatario", errors, StringComparison.Ordinal);

        string execution = Join(fixture.ExecutionLogLines());

        Assert.Contains("falló: Outlook rechazó al destinatario", execution, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reauthenticating_disposes_the_current_browser_before_asking_for_the_session_again()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(new RecipientSeed("1001", "uno@ejemplo.test"));

        // B6: se anota si el navegador —dueño del perfil de Edge— ya estaba cerrado en cada comprobación de sesión.
        List<bool> disposedOnEnsure = [];
        fixture.Session.OnEnsure = () => disposedOnEnsure.Add(fixture.Browser.Disposed);

        fixture.Session.Enqueue(FakeOutlookSessionService.ActiveResult, FakeOutlookSessionService.ActiveResult);
        fixture.Browser.EnqueueSend(OutlookSendResult.SessionExpired(), OutlookSendResult.Sent);

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-103"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Equal(2, fixture.Session.EnsureCalls);
        Assert.Equal(2, fixture.Browsers.Created);

        // La primera comprobación abre el perfil; la segunda —ya con la sesión vencida— lo encuentra liberado.
        Assert.Equal(new[] { false, true }, disposedOnEnsure);
    }

    /// <summary>
    /// S102: el lote abre siempre en segundo plano —inicial y tras reautenticación— y pide la sesión en modo
    /// envío; el navegador se cierra siempre al terminar.
    /// </summary>
    [Fact]
    public async Task Sending_and_reauthenticating_open_headless_and_ask_the_session_in_send_mode()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(new RecipientSeed("1001", "uno@ejemplo.test"));

        fixture.Session.Enqueue(FakeOutlookSessionService.ActiveResult, FakeOutlookSessionService.ActiveResult);
        fixture.Browser.EnqueueSend(OutlookSendResult.SessionExpired(), OutlookSendResult.Sent);

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-104"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Equal(2, fixture.Session.EnsureCalls);
        Assert.Equal(2, fixture.Browsers.Created);
        Assert.All(fixture.Session.Modes, mode => Assert.Equal(OutlookSessionMode.Send, mode));
        Assert.Equal(2, fixture.Browser.OpenedHeadlessCount);
        Assert.Equal(0, fixture.Browser.OpenedVisibleCount);
        Assert.True(fixture.Browser.Disposed);
    }

    private static string Join(string[] lines) => string.Join('\n', lines);
}
