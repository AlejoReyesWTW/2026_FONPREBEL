using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// §2.30 r28 (spec 0.53, S150): antes de enviar se comprueba el «De» del mensaje ya compuesto. El servicio lleva
/// la cuenta configurada como remitente esperado en cada mensaje y, cuando el navegador rechaza el envío porque
/// el «De» no corresponde, el destinatario queda FALLIDO con ese motivo, sin direcciones ni asuntos en la bitácora.
/// </summary>
public sealed class EmailSendFromAccountTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string Secret = "Clave-De-Prueba-2026";
    private const string RecipientAddress = "destinatario.uno@ejemplo.test";

    [Fact]
    public async Task S150_el_mensaje_enviado_lleva_el_remitente_esperado_configurado()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);
        int batchId = await fixture.CreateBatchAsync(new RecipientSeed("1001", RecipientAddress));

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-301", "NOVIEMBRE 2026"));

        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);
        OutlookEmailMessage sent = Assert.Single(fixture.Browser.SentMessages);
        Assert.Equal(Account, sent.ExpectedFrom);
        Assert.Equal(RecipientAddress, sent.To);
    }

    [Fact]
    public async Task S150_un_De_distinto_del_configurado_no_envia_y_deja_el_motivo_sin_direcciones_ni_asuntos()
    {
        using EmailSendingFixture fixture = new();
        await fixture.SetActiveEmailAsync(Account, Secret);
        int batchId = await fixture.CreateBatchAsync(
            new RecipientSeed("1001", RecipientAddress),
            new RecipientSeed("1002", "destinatario.dos@ejemplo.test"));

        // El navegador comprueba el «De» del compositor: el primero no coincide con la cuenta configurada.
        fixture.Browser.SendHandler = message => string.Equals(message.To, RecipientAddress, StringComparison.OrdinalIgnoreCase)
            ? OutlookSendResult.Failed(EmailSendText.FromMismatchReason)
            : OutlookSendResult.Sent;

        EmailSendRunResult result = await fixture.Service.SendBatchAsync(
            new EmailSendRequest(batchId, "2026-11-302", "NOVIEMBRE 2026"));

        // §2.30 r28: el destinatario con el «De» equivocado no sale y queda FALLIDO con el motivo; la tanda sigue.
        Assert.Equal(EmailSendRunOutcome.Completed, result.Outcome);
        Assert.Equal(1, result.Sent);
        Assert.Equal(1, result.Failed);

        BatchRecipient rejected = await fixture.ReadRecipientAsync(batchId, "1001");
        Assert.Equal(SendStatus.FALLIDO, rejected.SendStatus);
        Assert.Equal("ENVIO_FALLIDO", rejected.LastErrorCode);
        Assert.Equal(EmailSendText.FromMismatchReason, rejected.LastErrorMessage);
        Assert.DoesNotContain("@", rejected.LastErrorMessage!, StringComparison.Ordinal);

        Assert.Equal(SendStatus.ENVIADO, (await fixture.ReadRecipientAsync(batchId, "1002")).SendStatus);

        string logs = string.Join(
            '\n',
            fixture.ExecutionLogLines().Concat(fixture.ErrorLogLines()).Concat(fixture.InconsistencyLogLines()));
        Assert.Contains(EmailSendText.FromMismatchReason, logs, StringComparison.Ordinal);
        Assert.DoesNotContain(Account, logs, StringComparison.Ordinal);
        Assert.DoesNotContain(RecipientAddress, logs, StringComparison.Ordinal);
        Assert.DoesNotContain("Cuenta de cobro", logs, StringComparison.Ordinal);
    }

    [Fact]
    public void S150_el_motivo_del_De_equivocado_dice_que_la_sesion_no_corresponde_y_no_lleva_direcciones()
    {
        Assert.Contains("sesión", EmailSendText.FromMismatchReason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no corresponde", EmailSendText.FromMismatchReason, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@", EmailSendText.FromMismatchReason, StringComparison.Ordinal);
    }
}
