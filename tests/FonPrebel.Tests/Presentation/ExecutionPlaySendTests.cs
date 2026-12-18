using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Pdf;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Logging;
using Microsoft.EntityFrameworkCore;
using Wpf.Ui.Controls;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S84 (spec 0.36 §2.26, §2.28 r1-r4 y §3 Fase 3): la fase 3 queda COMPLETADA cuando se generaron todos los
/// PDFs posibles aunque queden jubilados sin documento, con el aviso de cuántos quedaron así; y el play único
/// —con la leyenda y el nombre accesible «Enviar correos»— ejecuta la fase 4 sobre el lote que espera envío.
/// Sin correo activo o sin destinatarios enviables el play queda inactivo con su leyenda.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionPlaySendTests
{
    private const string CompleteEmail = "completo@ejemplo.test";

    /// <summary>
    /// §3 Fase 3: con 61 de 61 PDFs posibles generados y jubilados sin documento, la fase queda COMPLETADA y la
    /// pantalla avisa cuántos quedaron sin documento. El jubilado sin documento conserva su estado de hoy.
    /// </summary>
    [Fact]
    public async Task Phase_three_is_completed_when_all_possible_pdfs_are_generated_even_with_a_retiree_without_document()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.RunAsync();

        using (AppDbContext context = fixture.Context())
        {
            BatchExecution execution = await context.BatchExecutions.SingleAsync();
            PhaseExecution phase3 = await context.PhaseExecutions
                .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 3);

            Assert.Equal(PhaseStatus.COMPLETADA, phase3.Status);
            Assert.Null(phase3.LastErrorCode);
        }

        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.PdfPhase.StateLabel);
        Assert.Equal("1 de 1 PDFs", fixture.Execution.PdfProgressText);
        Assert.Contains("1 de 1 PDFs", fixture.Execution.PdfOutcomeText, StringComparison.Ordinal);
        Assert.Contains("1 jubilado quedó sin documento", fixture.Execution.PdfOutcomeText, StringComparison.Ordinal);

        // El jubilado sin documento sigue registrado como hoy: sin archivo y con su motivo.
        BatchRecipient withoutDocument = await fixture.ReadRecipientAsync(ExecutionPdfFixture.IncompleteCedula);

        Assert.Equal(PdfStatus.FALLIDO, withoutDocument.PdfStatus);
        Assert.Null(withoutDocument.PdfPath);
        Assert.Contains("CUOTA MENSUAL", withoutDocument.LastErrorMessage!, StringComparison.Ordinal);
    }

    /// <summary>
    /// §2.28 r2: con la fase 3 COMPLETADA y el lote esperando envío, el play sigue verde vivo con el ícono de
    /// play, su leyenda, su tooltip y su nombre accesible dicen «Enviar correos», y al pulsarlo envía.
    /// </summary>
    [Fact]
    public async Task With_phase_three_completed_and_a_sendable_recipient_the_play_says_send_emails_and_sends()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.IsAwaitingSend);
        Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, fixture.Execution.ActionState);
        Assert.Equal(SymbolRegular.Play24, fixture.Execution.PrimaryActionSymbol);
        Assert.True(fixture.Execution.PrimaryActionIsEnabled);
        Assert.True(fixture.Execution.PrimaryActionCommand.CanExecute(null));
        Assert.Equal("Enviar correos", fixture.Execution.PrimaryActionLegend);
        Assert.Equal("Enviar correos", fixture.Execution.PrimaryActionToolTip);
        Assert.Equal("Enviar correos", fixture.Execution.PrimaryActionAutomationName);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.EmailBrowser.SendCalls);
        Assert.Equal(
            SendStatus.ENVIADO,
            (await fixture.ReadRecipientAsync(ExecutionPdfFixture.CompleteCedula)).SendStatus);
        Assert.False(fixture.Execution.IsAwaitingSend);

        using AppDbContext context = fixture.Context();
        Assert.Equal(BatchStatus.COMPLETADO, (await context.Batches.SingleAsync()).Status);
    }

    /// <summary>
    /// §2.28 r4: sin correo activo configurado el play no se habilita y la leyenda es la literal del spec.
    /// </summary>
    [Fact]
    public async Task Without_active_email_the_play_is_disabled_with_the_missing_email_legend()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.IsAwaitingSend);
        Assert.False(fixture.Execution.CanSendEmails);
        Assert.False(fixture.Execution.PrimaryActionIsEnabled);
        Assert.False(fixture.Execution.PrimaryActionCommand.CanExecute(null));
        Assert.Equal(EmailSettingsViewModel.MissingEmailLegend, fixture.Execution.PrimaryActionLegend);
        Assert.Equal(EmailSettingsViewModel.MissingEmailLegend, fixture.Execution.PrimaryActionToolTip);
        Assert.Equal("Enviar correos", fixture.Execution.PrimaryActionAutomationName);
        Assert.True(fixture.Execution.ShowsMissingEmailLegend);

        // Un botón que sólo puede negarse no existe: pulsarlo no envía nada.
        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(0, fixture.EmailBrowser.SendCalls);
    }

    /// <summary>
    /// §2.28 r4: con correo activo pero sin ningún jubilado con PDF GENERADO y correo, el play queda inactivo con
    /// la leyenda que dice por qué no hay nada que enviar.
    /// </summary>
    [Fact]
    public async Task With_no_sendable_recipient_the_play_is_disabled_with_its_legend()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.IsAwaitingSend);
        Assert.False(fixture.Execution.CanSendEmails);
        Assert.False(fixture.Execution.PrimaryActionIsEnabled);
        Assert.False(fixture.Execution.PrimaryActionCommand.CanExecute(null));
        Assert.Equal(EmailPhaseNotices.NoSendableRecipientsLegend, fixture.Execution.PrimaryActionLegend);
        Assert.NotEqual(EmailSettingsViewModel.MissingEmailLegend, fixture.Execution.PrimaryActionLegend);
        Assert.Equal("Enviar correos", fixture.Execution.PrimaryActionAutomationName);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(0, fixture.EmailBrowser.SendCalls);
    }

    /// <summary>
    /// §3 Fase 3: si falla la generación o la escritura de un documento que sí podía generarse, la fase queda
    /// Fallida y el play no ofrece el envío.
    /// </summary>
    [Fact]
    public async Task When_a_possible_pdf_cannot_be_generated_phase_three_is_failed_and_the_play_does_not_send()
    {
        using ExecutionPdfFixture fixture = new(
            reports: new FailingPdfReports(ExecutionPdfFixture.CompleteCedula),
            withIncompleteRetiree: false);

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(RunPhaseItem.FailedState, fixture.Execution.PdfPhase.StateLabel);
        Assert.Contains("1 archivo no se pudo escribir", fixture.Execution.PdfOutcomeText, StringComparison.Ordinal);
        Assert.False(fixture.Execution.IsAwaitingSend);
        Assert.Equal(ExecutionNotices.StartActionLegend, fixture.Execution.PrimaryActionLegend);
        Assert.Equal("Iniciar el proceso", fixture.Execution.PrimaryActionAutomationName);

        using AppDbContext context = fixture.Context();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();
        PhaseExecution phase3 = await context.PhaseExecutions
            .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 3);

        Assert.Equal(PhaseStatus.FALLIDA, phase3.Status);
        Assert.Equal("PDF_INCOMPLETO", phase3.LastErrorCode);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(0, fixture.EmailBrowser.SendCalls);
    }

    /// <summary>
    /// S84: al reabrir la aplicación o seleccionar el lote en Historial, la pantalla recupera que la fase 3 quedó
    /// COMPLETADA y el mismo play ejecuta la fase 4.
    /// </summary>
    [Fact]
    public async Task A_reopened_batch_with_phase_three_completed_offers_sending_from_the_same_play()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);

        // S130: al abrir la app un lote LISTO ya no se carga solo; el lote actual de la sesión sí se conserva.
        using ExecutionViewModel reopened = fixture.CreateReopenedScreen();
        await reopened.RefreshCommand.ExecuteAsync(null);
        Assert.False(reopened.HasBatch);

        ExecutionViewModel screen = fixture.Execution;
        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.True(screen.IsAwaitingSend);
        Assert.True(screen.PrimaryActionIsEnabled);
        Assert.True(screen.PrimaryActionCommand.CanExecute(null));
        Assert.Equal("Enviar correos", screen.PrimaryActionLegend);
        Assert.Equal("Enviar correos", screen.PrimaryActionAutomationName);

        await screen.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.EmailBrowser.SendCalls);

        using AppDbContext context = fixture.Context();
        Assert.Equal(BatchStatus.COMPLETADO, (await context.Batches.SingleAsync()).Status);
    }
}

/// <summary>Generador que devuelve un archivo vacío para una cédula: la fase 3 lo cuenta como escritura fallida.</summary>
internal sealed class FailingPdfReports(string cedula) : IPdfReportBuilder
{
    private readonly PdfReportBuilder _inner = new();

    public byte[] Build(PdfReportDocument document) =>
        document.Cedula == cedula ? [] : _inner.Build(document);
}
