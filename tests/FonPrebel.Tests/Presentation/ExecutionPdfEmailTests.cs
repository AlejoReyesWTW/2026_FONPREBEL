using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Logging;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// B1 (corrección del verificador independiente, S67 y Anexo B): la fase 3 lee de la hoja de la PLANILLA la
/// columna <c>CORREO ELECTRÓNICO</c> y la deja en el destinatario del lote, así el play «Enviar correos» se
/// habilita sin tener que fijar el correo a mano (S84). Si la columna no está o la celda viene vacía, el correo
/// queda nulo como antes y la fase 3 no se rompe.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionPdfEmailTests
{
    [Fact]
    public async Task The_email_column_of_the_planilla_fills_the_recipient_and_enables_sending()
    {
        using ExecutionPdfFixture fixture = new(
            withIncompleteRetiree: false,
            planillaEmail: ExecutionPdfFixture.PlanillaEmail);

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();

        BatchRecipient stored = await fixture.ReadRecipientAsync(ExecutionPdfFixture.CompleteCedula);

        Assert.Equal(ExecutionPdfFixture.PlanillaEmail, stored.Email);

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        // Sin llamar a SetRecipientEmail: el correo salió de la PLANILLA y el envío queda habilitado.
        Assert.True(fixture.Execution.CanSendEmails);
        Assert.True(fixture.Execution.PrimaryActionIsEnabled);
        Assert.Equal("Enviar correos", fixture.Execution.PrimaryActionLegend);

        bool sent = await fixture.Execution.SendEmailsAsync();

        Assert.True(sent);
        Assert.Equal(
            ExecutionPdfFixture.PlanillaEmail,
            Assert.Single(fixture.EmailBrowser.SentMessages).To);
    }

    [Fact]
    public async Task Without_the_email_column_the_recipient_stays_without_email_and_phase_three_still_runs()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();

        BatchRecipient stored = await fixture.ReadRecipientAsync(ExecutionPdfFixture.CompleteCedula);

        Assert.Null(stored.Email);
        Assert.Equal(PdfStatus.GENERADO, stored.PdfStatus);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.PdfPhase.StateLabel);

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.CanSendEmails);
        Assert.False(fixture.Execution.PrimaryActionIsEnabled);
    }
}
