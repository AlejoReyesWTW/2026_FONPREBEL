using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Logging;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// T13 y §2.30 r13-r14 (spec 0.31, S67): la fase 4 desde la pantalla sobre libros reales y base SQLite real.
/// Terminar la fase 3 deja el lote abierto esperando el envío; sin correo activo la fase 4 no arranca y queda
/// en cero; al terminar el envío el lote queda abierto esperando la fase 5, que ahora corre sola (S145).
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionSendEmailsTests
{
    [Fact]
    public async Task Finishing_phase_three_leaves_the_batch_open_and_phase_four_keeps_it_open_for_the_report()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.SetActiveEmailAsync();

        await fixture.RunAsync();

        using (AppDbContext context = fixture.Context())
        {
            Batch batch = await context.Batches.SingleAsync();
            BatchExecution execution = await context.BatchExecutions.SingleAsync();

            // §2.30 r14: al terminar la fase 3 el lote no se cierra COMPLETADO; queda abierto esperando el envío.
            Assert.Equal(BatchStatus.LISTO, batch.Status);
            Assert.Equal(BatchStatus.LISTO, execution.Status);
            Assert.Null(execution.FinishedAtUtc);
        }

        Assert.NotNull(await fixture.State.GetActiveBatchAsync());
        Assert.Null(await fixture.State.FindResumableAsync());

        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, "completo@ejemplo.test");

        bool sent = await fixture.Execution.SendEmailsAsync();

        Assert.True(sent);
        Assert.Equal(1, fixture.EmailBrowser.SendCalls);

        using (AppDbContext context = fixture.Context())
        {
            Batch batch = await context.Batches.SingleAsync();
            BatchExecution execution = await context.BatchExecutions.SingleAsync();

            // S145: la fase 4 ya no cierra el lote; lo cierra la fase 5, que corre sola al terminar el envío.
            Assert.Equal(BatchStatus.LISTO, batch.Status);
            Assert.Equal(BatchStatus.LISTO, execution.Status);
            Assert.Null(execution.FinishedAtUtc);

            BatchRecipient recipient = await context.BatchRecipients
                .SingleAsync(row => row.Cedula == ExecutionPdfFixture.CompleteCedula);

            Assert.Equal(SendStatus.ENVIADO, recipient.SendStatus);
            Assert.NotNull(recipient.ConfirmedAtUtc);

            PhaseExecution phase4 = await context.PhaseExecutions
                .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 4);

            Assert.Equal(PhaseStatus.COMPLETADA, phase4.Status);
        }

        // S91: al cerrar el lote en COMPLETADO los anillos conservan el avance logrado; la base conserva el resultado.
        RunProgress progress = fixture.Execution.RunProgress;

        Assert.Equal(4, progress.For(4).ClosedCount);
        Assert.Equal(4, progress.For(4).Total);
        Assert.Equal(5, progress.For(1).ClosedCount);
        Assert.Equal(8, progress.For(2).ClosedCount);
        Assert.Equal(5, progress.For(3).ClosedCount);
        Assert.Equal(22, progress.ClosedCount);
        Assert.Equal(88, progress.Percent);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.EmailPhase.StateLabel);
    }

    [Fact]
    public async Task Without_an_active_email_phase_four_does_not_start_and_stays_at_zero()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, "completo@ejemplo.test");

        bool sent = await fixture.Execution.SendEmailsAsync();

        Assert.False(sent);
        Assert.Equal(0, fixture.EmailBrowser.SendCalls);
        Assert.Equal(0, fixture.EmailSession.EnsureCalls);
        Assert.Equal(0, fixture.Execution.RunProgress.For(4).ClosedCount);
        Assert.Equal(RunPhaseItem.PendingState, fixture.Execution.EmailPhase.StateLabel);
        Assert.Contains(
            EmailSendText.NotConfiguredLegend,
            fixture.Execution.EmailOutcomeText,
            StringComparison.Ordinal);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();

        Assert.Equal(BatchStatus.LISTO, batch.Status);
        Assert.Equal(BatchStatus.LISTO, execution.Status);
        Assert.Equal(
            SendStatus.PENDIENTE,
            (await context.BatchRecipients.SingleAsync(
                row => row.Cedula == ExecutionPdfFixture.CompleteCedula)).SendStatus);
        Assert.Equal(
            PhaseStatus.PENDIENTE,
            (await context.PhaseExecutions.SingleAsync(
                row => row.BatchExecutionId == execution.Id && row.Phase == 4)).Status);
    }

    [Fact]
    public async Task Cancelling_between_emails_stops_the_batch_without_sending_the_next_one()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.SetActiveEmailAsync();

        await fixture.RunAsync();

        int batchId;

        using (AppDbContext reading = fixture.Context())
        {
            batchId = (await reading.Batches.SingleAsync()).Id;
        }

        string secondCedula = "9999999";
        string secondPdf = fixture.PdfPathFor(secondCedula);
        File.Copy(fixture.PdfPathFor(ExecutionPdfFixture.CompleteCedula), secondPdf);

        BatchOperationResult registered = await fixture.Recipients.RegisterAsync(
            batchId,
            [new RecipientRegistration(secondCedula, "JUBILADO SEGUNDO", "segundo@ejemplo.test")]);

        Assert.True(registered.Succeeded, registered.Detail);

        BatchOperationResult pdf = await fixture.Recipients.UpdatePdfStatusAsync(
            new RecipientPdfUpdate(batchId, secondCedula, PdfStatus.GENERADO, secondPdf));

        Assert.True(pdf.Succeeded, pdf.Detail);
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, "completo@ejemplo.test");

        fixture.EmailBrowser.OnSend = _ => fixture.Execution.CancelCommand.Execute(null);

        bool sent = await fixture.Execution.SendEmailsAsync();

        Assert.False(sent);
        Assert.Equal(1, fixture.EmailBrowser.SendCalls);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();

        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, batch.Status);
        Assert.Equal(
            SendStatus.ENVIADO,
            (await context.BatchRecipients.SingleAsync(
                row => row.Cedula == ExecutionPdfFixture.CompleteCedula)).SendStatus);
        Assert.Equal(
            SendStatus.PENDIENTE,
            (await context.BatchRecipients.SingleAsync(row => row.Cedula == secondCedula)).SendStatus);
    }
}
