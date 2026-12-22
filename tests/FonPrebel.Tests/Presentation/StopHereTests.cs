using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Logging;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// T15 y T35 / S87 (§2.27 «Las dos paradas», §2.28 r11-r12 y §2.30 r12): «Detener aquí» corta la tanda sin
/// borrar ni mover nada y deja el lote <c>TERMINADO_POR_ANALISTA</c> («Terminado por el analista»), mientras
/// «Cancelar y deshacer» conserva su descarte como <c>CANCELADO_POR_ANALISTA</c> y su modal dice que los correos
/// ya enviados no se pueden desenviar.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class StopHereTests
{
    [Fact]
    public async Task Stopping_here_between_emails_sends_the_current_one_and_leaves_the_rest_pending_without_touching_files()
    {
        using ExecutionPdfFixture fixture = new();
        await SeedThreeEmailBatchAsync(fixture);

        fixture.Dialog.StopResponse = true;
        fixture.EmailBrowser.OnSend = _ => fixture.Execution.StopHereCommand.Execute(null);

        bool sent = await fixture.Execution.SendEmailsAsync();

        Assert.False(sent);
        Assert.Equal(1, fixture.EmailBrowser.SendCalls);
        Assert.Equal(1, fixture.Dialog.StopRequestCount);
        Assert.Equal(ExecutionViewModel.StopHereConfirmationTitle, fixture.Dialog.LastStopTitle);
        Assert.Equal(ExecutionViewModel.StopHereConfirmationMessage, fixture.Dialog.LastStopMessage);
        Assert.Equal(ExecutionViewModel.StopHereConfirmLabel, fixture.Dialog.LastStopConfirmLabel);
        Assert.Equal(ExecutionViewModel.StopHereDeclineLabel, fixture.Dialog.LastStopDeclineLabel);

        int batchId;

        using (AppDbContext context = fixture.Context())
        {
            Batch batch = await context.Batches.SingleAsync();
            BatchExecution execution = await context.BatchExecutions.SingleAsync();
            batchId = batch.Id;

            Assert.Equal("TERMINADO_POR_ANALISTA", batch.Status.ToString());
            Assert.Equal("TERMINADO_POR_ANALISTA", execution.Status.ToString());
            Assert.NotNull(execution.FinishedAtUtc);

            List<BatchRecipient> recipients = await context.BatchRecipients
                .Where(row => row.BatchId == batchId)
                .ToListAsync();
            List<BatchRecipient> sendable = recipients
                .Where(row => !string.IsNullOrWhiteSpace(row.Email))
                .ToList();

            Assert.Equal(3, sendable.Count);
            Assert.Single(sendable, row => row.SendStatus == SendStatus.ENVIADO);
            Assert.Equal(2, sendable.Count(row => row.SendStatus == SendStatus.PENDIENTE));

            PhaseExecution phase4 = await context.PhaseExecutions
                .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 4);

            Assert.Equal(PhaseStatus.CANCELADA, phase4.Status);
            Assert.Equal("TERMINADO_POR_ANALISTA", phase4.LastErrorCode);
            Assert.False(string.IsNullOrWhiteSpace(phase4.LastErrorMessage));
        }

        // No se borra ni se mueve nada: los PDFs siguen en la carpeta de salida y no se crea la carpeta de descartados.
        foreach (string cedula in new[] { ExecutionPdfFixture.CompleteCedula, "9999997", "9999998" })
        {
            Assert.True(
                File.Exists(fixture.PdfPathFor(cedula)),
                $"el PDF de {cedula} debía quedarse donde estaba.");
        }

        Assert.False(
            Directory.Exists(Path.Combine(fixture.OutputFolder, BatchFolderResolver.PdfFolderName, BatchFolderResolver.DiscardedFolderName)),
            "«Detener aquí» no puede crear la carpeta de descartados ni la copia de evidencia.");

        // La PLANILLA no se restaura: queda como la dejó escrita la fase 2.
        Assert.NotEqual(fixture.OriginalPlanillaHash, ExecutionPdfFixture.Hash(fixture.PlanillaPath));

        // El play queda disponible y el lote no se ofrece para reanudar ni como lote activo.
        Assert.True(fixture.Execution.CanStart);
        Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, fixture.Execution.ActionState);
        Assert.False(fixture.Execution.ShowsCancelAction);
        Assert.False(fixture.Execution.ShowsStopHereAction);
        Assert.False(fixture.Execution.CanStopHere);
        Assert.Null(await fixture.State.FindResumableAsync());
        Assert.Null(await fixture.State.GetActiveBatchAsync());

        BatchOperationResult<ExecutionAppended> resumed = await fixture.Batches.ResumeAsync(batchId);

        Assert.False(resumed.Succeeded);
        Assert.Equal(BatchOutcome.InvalidExecutionState, resumed.Outcome);
    }

    [Fact]
    public async Task Stopping_here_without_confirming_lets_the_whole_send_finish()
    {
        using ExecutionPdfFixture fixture = new();
        await SeedThreeEmailBatchAsync(fixture);

        fixture.Dialog.StopResponse = false;

        int requested = 0;
        fixture.EmailBrowser.OnSend = _ =>
        {
            if (requested++ == 0)
            {
                fixture.Execution.StopHereCommand.Execute(null);
            }
        };

        bool sent = await fixture.Execution.SendEmailsAsync();

        Assert.True(sent);
        Assert.Equal(3, fixture.EmailBrowser.SendCalls);
        Assert.Equal(1, fixture.Dialog.StopRequestCount);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();

        // S145: la fase 4 ya no cierra el lote; lo cierra la fase 5, que corre sola al terminar el envío.
        Assert.Equal(BatchStatus.LISTO, batch.Status);
        Assert.Equal(BatchStatus.LISTO, execution.Status);

        List<BatchRecipient> sendable = (await context.BatchRecipients.ToListAsync())
            .Where(row => !string.IsNullOrWhiteSpace(row.Email))
            .ToList();

        Assert.Equal(3, sendable.Count);
        Assert.All(sendable, row => Assert.Equal(SendStatus.ENVIADO, row.SendStatus));

        PhaseExecution phase4 = await context.PhaseExecutions
            .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 4);

        Assert.Equal(PhaseStatus.COMPLETADA, phase4.Status);
    }

    [Fact]
    public async Task Stopping_here_does_not_discard_pdfs_or_restore_the_planilla_like_cancel_and_undo_does()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports);

        fixture.Dialog.StopResponse = true;
        reports.AfterFirstBuild = () => fixture.Execution.StopHereCommand.Execute(null);

        await fixture.RunAsync();

        string generatedPdf = fixture.PdfPathFor(ExecutionPdfFixture.CompleteCedula);

        Assert.True(File.Exists(generatedPdf), "el PDF generado tiene que quedarse en la carpeta de salida.");
        Assert.False(
            Directory.Exists(Path.Combine(fixture.OutputFolder, BatchFolderResolver.PdfFolderName, BatchFolderResolver.DiscardedFolderName)),
            "«Detener aquí» no mueve PDFs ni guarda la copia de evidencia.");

        // La PLANILLA queda como la dejó la fase 2: no vuelve al respaldo.
        Assert.NotEqual(fixture.OriginalPlanillaHash, ExecutionPdfFixture.Hash(fixture.PlanillaPath));

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();
        BatchRecipient recipient = await context.BatchRecipients
            .SingleAsync(row => row.Cedula == ExecutionPdfFixture.CompleteCedula);

        Assert.Equal("TERMINADO_POR_ANALISTA", batch.Status.ToString());
        Assert.Equal("TERMINADO_POR_ANALISTA", execution.Status.ToString());
        Assert.Equal(PdfStatus.GENERADO, recipient.PdfStatus);
        Assert.Equal(generatedPdf, recipient.PdfPath);
        Assert.Contains("No se borró ni se movió", fixture.Execution.RunResultText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancel_and_undo_modal_says_sent_emails_cannot_be_unsent()
    {
        // §2.27 regla 3: el texto aprobado sale de una constante pública y dice sin adornos que un correo que
        // salió, salió.
        Assert.Contains("no se pueden desenviar", ExecutionViewModel.CancelConfirmationMessage, StringComparison.Ordinal);
        Assert.Contains("un correo que salió, salió", ExecutionViewModel.CancelConfirmationMessage, StringComparison.Ordinal);
        Assert.Equal("Sí, cancelar y deshacer", ExecutionViewModel.CancelConfirmLabel);
        Assert.Equal("No, seguir", ExecutionViewModel.CancelDeclineLabel);
        Assert.Equal("Sí, detener aquí", ExecutionViewModel.StopHereConfirmLabel);
        Assert.Equal("No, seguir", ExecutionViewModel.StopHereDeclineLabel);

        using CancelRunFixture fixture = new();

        fixture.Dialog.CancelResponse = true;
        fixture.Dialog.WhileConfirmingWrite = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        Assert.Equal(ExecutionViewModel.CancelConfirmationTitle, fixture.Dialog.LastCancelTitle);
        Assert.Equal(ExecutionViewModel.CancelConfirmationMessage, fixture.Dialog.LastCancelMessage);
        Assert.Equal(ExecutionViewModel.CancelConfirmLabel, fixture.Dialog.LastCancelConfirmLabel);
        Assert.Equal(ExecutionViewModel.CancelDeclineLabel, fixture.Dialog.LastCancelDeclineLabel);
    }

    /// <summary>Deja un lote abierto esperando el envío con tres destinatarios con PDF y correo.</summary>
    private static async Task SeedThreeEmailBatchAsync(ExecutionPdfFixture fixture)
    {
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();

        string source = fixture.PdfPathFor(ExecutionPdfFixture.CompleteCedula);

        foreach (string cedula in new[] { "9999997", "9999998" })
        {
            File.Copy(source, fixture.PdfPathFor(cedula));
            await fixture.AddRecipientAsync(cedula, cedula + "@ejemplo.test");
        }

        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, "completo@ejemplo.test");
    }
}
