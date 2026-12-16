using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// §2.30 r17 (spec 0.34, S81): la fase 4 lee la Copia (CC) configurada una vez por tanda, la lleva como lista
/// de direcciones en el mensaje y, si el navegador no puede agregarla, ese destinatario queda FALLIDO con el
/// motivo exacto y la tanda sigue. Sin copia, el mensaje no lleva direcciones y nada más cambia.
/// </summary>
public sealed class EmailCcSendingTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";
    private const string Copy = " copia.uno@ejemplo.test ; copia.dos@ejemplo.test, copia.tres@ejemplo.test ";

    private static readonly string[] ParsedCopy =
    [
        "copia.uno@ejemplo.test",
        "copia.dos@ejemplo.test",
        "copia.tres@ejemplo.test",
    ];

    [Fact]
    public async Task Sending_carries_the_configured_copy_addresses_parsed_and_trimmed()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret, Copy);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "uno@ejemplo.test"),
            new RecipientSeed("1002", "dos@ejemplo.test"));

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-201", "NOVIEMBRE 2026"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(2, result.Sent);
        Assert.Equal(2, fixture.Browser.SentMessages.Count);
        Assert.All(fixture.Browser.SentMessages, message => Assert.Equal(ParsedCopy, message.Cc));

        // §2.30 r17 y S81(5): la copia nunca se escribe en las bitácoras.
        string logs = string.Join(
            '\n',
            fixture.ExecutionLogLines().Concat(fixture.ErrorLogLines()).Concat(fixture.InconsistencyLogLines()));

        foreach (string address in ParsedCopy)
        {
            Assert.DoesNotContain(address, logs, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_copy_is_read_once_for_the_whole_batch()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret, "original@ejemplo.test");

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "uno@ejemplo.test"),
            new RecipientSeed("1002", "dos@ejemplo.test"));

        int sends = 0;
        fixture.Browser.SendAsyncHandler = async (message, cancellationToken) =>
        {
            sends++;
            if (sends == 1)
            {
                Assert.True((await fixture.Store.WriteAsync(
                    Account,
                    string.Empty,
                    "cambiada@ejemplo.test",
                    cancellationToken)).Succeeded);
            }

            return OutlookSendResult.Sent;
        };

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-202"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(2, fixture.Browser.SendCalls);
        Assert.All(
            fixture.Browser.SentMessages,
            message => Assert.Equal(new[] { "original@ejemplo.test" }, message.Cc));
    }

    [Fact]
    public async Task Without_configured_copy_the_message_carries_an_empty_copy_list()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);

        int batchId = await fixture.CreateBatchAsync(new RecipientSeed("1001", "uno@ejemplo.test"));

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-203"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Empty(Assert.Single(fixture.Browser.SentMessages).Cc);
    }

    [Fact]
    public async Task A_failure_to_add_the_copy_marks_that_recipient_FALLIDO_with_the_exact_reason_and_the_batch_continues()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret, Copy);

        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", "uno@ejemplo.test"),
            new RecipientSeed("1002", "dos@ejemplo.test"));

        fixture.Browser.EnqueueSend(
            OutlookSendResult.Failed(EmailSendText.CcFailureReason),
            OutlookSendResult.Sent);

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-204"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Equal(1, result.Failed);
        Assert.Equal(2, fixture.Browser.SendCalls);

        var failed = await fixture.ReadRecipientAsync(batchId, "1001");

        Assert.Equal(SendStatus.FALLIDO, failed.SendStatus);
        Assert.Equal("No se pudo agregar la copia (CC) en Outlook.", failed.LastErrorMessage);
        Assert.Equal("ENVIO_FALLIDO", failed.LastErrorCode);
        Assert.Null(failed.ConfirmedAtUtc);
        Assert.Equal(SendStatus.ENVIADO, (await fixture.ReadRecipientAsync(batchId, "1002")).SendStatus);

        string execution = string.Join('\n', fixture.ExecutionLogLines());

        Assert.Contains("No se pudo agregar la copia (CC) en Outlook.", execution, StringComparison.Ordinal);
    }

    [Fact]
    public void The_copy_failure_reason_is_the_exact_stable_text()
    {
        Assert.Equal("No se pudo agregar la copia (CC) en Outlook.", EmailSendText.CcFailureReason);
    }
}
