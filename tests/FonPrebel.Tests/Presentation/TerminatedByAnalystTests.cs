using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.ViewModels.History;
using FonPrebel.Presentation.ViewModels.Metrics;
using FonPrebel.Tests.History;
using FonPrebel.Tests.Logging;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// T35 / S87 (spec 0.38, §2.27 r2 y r5, §2.31): «Detener aquí» deja el lote <c>TERMINADO_POR_ANALISTA</c>
/// («Terminado por el analista») conservando todo como quedó; «Cancelar y deshacer» sigue deshaciendo y deja
/// <c>CANCELADO_POR_ANALISTA</c>; las dos paradas están disponibles también con el lote esperando envío o ya
/// completado.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class TerminatedByAnalystTests
{
    private const string Terminated = "TERMINADO_POR_ANALISTA";
    private const string CancelledByAnalyst = "CANCELADO_POR_ANALISTA";
    private const string TerminatedLabel = "Terminado por el analista";

    [Fact]
    public async Task Stop_here_on_a_batch_awaiting_send_keeps_everything_and_marks_it_terminated_by_the_analyst()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.RunAsync();

        string writtenHash = ExecutionPdfFixture.Hash(fixture.PlanillaPath);

        // §2.27 r5: con el lote esperando envío, las dos paradas están disponibles.
        Assert.True(fixture.Execution.ShowsStopHereAction);
        Assert.True(fixture.Execution.ShowsCancelAction);
        Assert.True(fixture.Execution.CanStopHere);
        Assert.True(fixture.Execution.CanCancel);

        fixture.Dialog.StopResponse = true;

        await InvokeAsync(fixture.Execution.StopHereCommand);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();
        BatchRecipient recipient = await context.BatchRecipients
            .SingleAsync(row => row.Cedula == ExecutionPdfFixture.CompleteCedula);
        PhaseExecution phase3 = await context.PhaseExecutions
            .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 3);

        Assert.Equal(Terminated, batch.Status.ToString());
        Assert.Equal(Terminated, execution.Status.ToString());
        Assert.NotNull(execution.FinishedAtUtc);
        Assert.Equal(PhaseStatus.COMPLETADA, phase3.Status);

        // No se borra ni se mueve nada: la PLANILLA queda como quedó escrita, los PDFs donde están y no hay descartados.
        Assert.Equal(writtenHash, ExecutionPdfFixture.Hash(fixture.PlanillaPath));
        Assert.NotEqual(fixture.OriginalPlanillaHash, ExecutionPdfFixture.Hash(fixture.PlanillaPath));
        Assert.True(File.Exists(fixture.PdfPathFor(ExecutionPdfFixture.CompleteCedula)));
        Assert.False(
            Directory.Exists(Path.Combine(fixture.OutputFolder, BatchFolderResolver.PdfFolderName, BatchFolderResolver.DiscardedFolderName)));
        Assert.Equal(PdfStatus.GENERADO, recipient.PdfStatus);
        Assert.Equal(fixture.PdfPathFor(ExecutionPdfFixture.CompleteCedula), recipient.PdfPath);
        Assert.Equal(TerminatedLabel, fixture.Execution.BatchStatusText);

        await AssertTerminalAndPlayOffersNewRunAsync(fixture, batch.Id, execution.Id);
    }

    [Fact]
    public async Task Stop_here_on_a_completed_batch_keeps_everything_and_marks_it_terminated_by_the_analyst()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, "completo@ejemplo.test");
        Assert.True(await fixture.Execution.SendEmailsAsync());

        string writtenHash = ExecutionPdfFixture.Hash(fixture.PlanillaPath);

        // §2.27 r5: con el lote ya completado, las dos paradas siguen disponibles.
        Assert.True(fixture.Execution.ShowsStopHereAction);
        Assert.True(fixture.Execution.ShowsCancelAction);
        Assert.True(fixture.Execution.CanStopHere);
        Assert.True(fixture.Execution.CanCancel);

        fixture.Dialog.StopResponse = true;

        await InvokeAsync(fixture.Execution.StopHereCommand);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();
        BatchRecipient recipient = await context.BatchRecipients
            .SingleAsync(row => row.Cedula == ExecutionPdfFixture.CompleteCedula);

        Assert.Equal(Terminated, batch.Status.ToString());
        Assert.Equal(Terminated, execution.Status.ToString());
        Assert.Equal(SendStatus.ENVIADO, recipient.SendStatus);
        Assert.Equal(PdfStatus.GENERADO, recipient.PdfStatus);
        Assert.Equal(writtenHash, ExecutionPdfFixture.Hash(fixture.PlanillaPath));
        Assert.True(File.Exists(fixture.PdfPathFor(ExecutionPdfFixture.CompleteCedula)));
        Assert.False(
            Directory.Exists(Path.Combine(fixture.OutputFolder, BatchFolderResolver.PdfFolderName, BatchFolderResolver.DiscardedFolderName)));
        Assert.Equal(TerminatedLabel, fixture.Execution.BatchStatusText);

        await AssertTerminalAndPlayOffersNewRunAsync(fixture, batch.Id, execution.Id);
    }

    [Fact]
    public async Task Cancel_and_undo_on_a_batch_awaiting_send_restores_the_planilla_moves_pdfs_and_discards_it()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.RunAsync();

        Assert.True(fixture.Execution.ShowsCancelAction);
        Assert.True(fixture.Execution.CanCancel);

        await InvokeAsync(fixture.Execution.CancelCommand);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();
        BatchRecipient recipient = await context.BatchRecipients
            .SingleAsync(row => row.Cedula == ExecutionPdfFixture.CompleteCedula);

        Assert.Equal(CancelledByAnalyst, batch.Status.ToString());
        Assert.Equal(CancelledByAnalyst, execution.Status.ToString());
        Assert.Equal(fixture.OriginalPlanillaHash, ExecutionPdfFixture.Hash(fixture.PlanillaPath));
        Assert.Equal(PdfStatus.DESCARTADO, recipient.PdfStatus);
        Assert.True(File.Exists(recipient.PdfPath));
        Assert.False(File.Exists(fixture.PdfPathFor(ExecutionPdfFixture.CompleteCedula)));

        // S143: la copia de evidencia de la PLANILLA va en la carpeta del lote descartado, la misma de sus PDFs.
        string batchFolder = fixture.DiscardedBatchFolder;

        Assert.Contains(Directory.GetFiles(batchFolder), path =>
            Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase));

        Assert.Equal("Cancelado por el analista", fixture.Execution.BatchStatusText);

        await AssertDiscardedAndPlayOffersNewRunAsync(fixture, batch.Id);
    }

    [Fact]
    public async Task Cancel_and_undo_on_a_completed_batch_still_restores_and_discards_it()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, "completo@ejemplo.test");
        Assert.True(await fixture.Execution.SendEmailsAsync());

        Assert.True(fixture.Execution.ShowsCancelAction);
        Assert.True(fixture.Execution.CanCancel);

        await InvokeAsync(fixture.Execution.CancelCommand);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();
        BatchRecipient recipient = await context.BatchRecipients
            .SingleAsync(row => row.Cedula == ExecutionPdfFixture.CompleteCedula);

        Assert.Equal(CancelledByAnalyst, batch.Status.ToString());
        Assert.Equal(CancelledByAnalyst, execution.Status.ToString());
        Assert.NotNull(execution.FinishedAtUtc);
        Assert.Equal(fixture.OriginalPlanillaHash, ExecutionPdfFixture.Hash(fixture.PlanillaPath));
        Assert.Equal(PdfStatus.DESCARTADO, recipient.PdfStatus);
        Assert.True(File.Exists(recipient.PdfPath));

        await AssertDiscardedAndPlayOffersNewRunAsync(fixture, batch.Id);
    }

    [Fact]
    public async Task The_new_status_has_its_label_colour_history_row_metrics_and_terminal_rules()
    {
        Assert.True(
            Enum.TryParse(Terminated, ignoreCase: false, out BatchStatus terminated),
            "El estado TERMINADO_POR_ANALISTA tiene que existir en BatchStatus.");

        Assert.Equal(TerminatedLabel, ExecutionLabels.BatchStatusLabel(terminated));
        Assert.Equal(ExecutionLabels.CompletedColor, ExecutionLabels.BatchStatusColor(terminated));

        Assert.True(BatchStatusRules.IsTerminal(terminated));
        Assert.False(BatchStatusRules.IsRecoverable(terminated));
        Assert.False(BatchStatusRules.IsDiscarded(terminated));

        BatchHistoryEntry entry = HistoryTestData.Entry(3, "FP-2026-11-003", terminated);
        HistoryBatchRow row = new(entry);

        Assert.Equal(TerminatedLabel, row.StatusText);
        Assert.Equal(ExecutionLabels.BatchStatusColor(terminated), row.StatusColor);
        Assert.Contains(TerminatedLabel, row.SummaryText, StringComparison.Ordinal);

        Assert.Equal(TerminatedLabel, BatchStatusText.For(terminated));

        BatchSummary summary = new(3, "FP-2026-11-003", 2026, 11, terminated, DateTime.UtcNow, 1);
        MetricsTotals totals = MetricsTotals.From([summary], [], failedBatchReads: 0);

        Assert.Equal(1, totals.BatchCount);
        Assert.Equal(0, totals.CancelledBatchCount);
        Assert.Equal(1, totals.TerminatedBatchCount);

        MetricCard batchCard = MetricsCardBuilder.Build(totals, "todos los lotes")
            .Single(card => card.Title == "Lotes registrados");

        Assert.Equal("0", batchCard.Details.Single(detail => detail.Label == "Lotes cancelados").Value);
        Assert.Equal("1", batchCard.Details.Single(detail => detail.Label == "Lotes terminados por el analista").Value);

        Assert.True(BatchStatusRules.IsFinishedByAnalyst(terminated));
    }

    private static async Task AssertTerminalAndPlayOffersNewRunAsync(
        ExecutionPdfFixture fixture,
        int batchId,
        int executionId)
    {
        // Un lote TERMINADO_POR_ANALISTA no es el lote activo, no se reanuda, no se envía ni se reintenta.
        Assert.Null(await fixture.State.FindResumableAsync());
        Assert.Null(await fixture.State.GetActiveBatchAsync());
        Assert.False(fixture.Execution.IsAwaitingSend);
        Assert.False(fixture.Execution.CanSendEmails);
        Assert.False(fixture.Execution.OffersRetryFailed);
        Assert.False(fixture.Execution.ShowsCancelAction);
        Assert.False(fixture.Execution.ShowsStopHereAction);
        Assert.True(fixture.Execution.CanStart);
        Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, fixture.Execution.ActionState);

        BatchOperationResult<ExecutionAppended> resumed = await fixture.Batches.ResumeAsync(batchId);

        Assert.False(resumed.Succeeded);
        Assert.Equal(BatchOutcome.InvalidExecutionState, resumed.Outcome);

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.HasBatch);
        Assert.False(fixture.Execution.IsResumeAvailable);
        Assert.False(fixture.Execution.IsBatchRunning);

        using AppDbContext context = fixture.Context();
        Assert.Single(await context.BatchExecutions.Where(item => item.Id == executionId).ToListAsync());
    }

    private static async Task AssertDiscardedAndPlayOffersNewRunAsync(ExecutionPdfFixture fixture, int batchId)
    {
        Assert.Null(await fixture.State.FindResumableAsync());
        Assert.Null(await fixture.State.GetActiveBatchAsync());
        Assert.False(fixture.Execution.IsAwaitingSend);
        Assert.False(fixture.Execution.CanSendEmails);
        Assert.False(fixture.Execution.OffersRetryFailed);
        Assert.False(fixture.Execution.ShowsCancelAction);
        Assert.False(fixture.Execution.ShowsStopHereAction);
        Assert.True(fixture.Execution.CanStart);
        Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, fixture.Execution.ActionState);

        BatchOperationResult<ExecutionAppended> resumed = await fixture.Batches.ResumeAsync(batchId);

        Assert.False(resumed.Succeeded);
        Assert.Equal(BatchOutcome.InvalidExecutionState, resumed.Outcome);
    }

    private static async Task InvokeAsync(ICommand command)
    {
        if (command is IAsyncRelayCommand asyncCommand)
        {
            await asyncCommand.ExecuteAsync(null);

            return;
        }

        command.Execute(null);
        await Task.Yield();
    }
}
