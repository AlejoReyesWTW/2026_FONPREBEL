using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Logging;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S91 y S161 (spec 0.58): los anillos, porcentajes y contadores conservan el avance logrado al terminar la
/// corrida —completada, fallida o detenida con «Detener aquí», en curso o con el lote cargado, con éxito o
/// fallo—; sólo «Cancelar y deshacer», que descarta lo hecho, los deja en 0. Una corrida nueva parte de cero y la
/// base conserva el resultado real del lote.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionProgressResetsTests
{
    [Fact]
    public async Task After_a_completed_run_the_rings_and_counters_keep_the_progress_achieved()
    {
        using RunFixture fixture = CompletedRunFixture();

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        RunProgress general = fixture.Execution.RunProgress;

        Assert.Equal(4, general.For(1).ClosedCount);
        Assert.Equal(7, general.For(2).ClosedCount);
        Assert.Equal(5, general.For(3).ClosedCount);
        Assert.Equal(5, general.For(3).OmittedCount);
        Assert.Equal(16, general.ClosedCount);
        Assert.Equal(64, general.Percent);
        Assert.Equal("64", general.PercentText);
        Assert.Equal(3, Assert.Single(general.OmittedPhases));
        Assert.Equal(4, fixture.Execution.Phases[0].ClosedCount);
        Assert.Equal(7, fixture.Execution.Phases[1].ClosedCount);
        Assert.Equal(5, fixture.Execution.Phases[2].ClosedCount);
    }

    [Fact]
    public async Task After_a_completed_run_with_a_warning_that_a_retiree_has_no_document_the_rings_keep_the_progress()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.RunAsync();

        Assert.Contains("quedó sin documento", fixture.Execution.PdfOutcomeText, StringComparison.Ordinal);

        RunProgress general = fixture.Execution.RunProgress;

        Assert.Equal(5, general.For(1).ClosedCount);
        Assert.Equal(8, general.For(2).ClosedCount);
        Assert.Equal(5, general.For(3).ClosedCount);
        Assert.Equal(18, general.ClosedCount);
        Assert.Equal(72, general.Percent);
        Assert.Equal("72", general.PercentText);
    }

    [Fact]
    public async Task After_a_failed_run_the_rings_and_counters_keep_the_progress_achieved()
    {
        using RunFixture fixture = CompletedRunFixture();
        fixture.Writer.Failure = new WorkbookWriteException("la verificación posterior no coincidió");

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(RunPhaseItem.FailedState, fixture.Execution.CompletePhase.StateLabel);

        RunProgress general = fixture.Execution.RunProgress;

        Assert.Equal(4, general.For(1).ClosedCount);
        Assert.Equal(3, general.For(2).ClosedCount);
        Assert.Equal(7, general.ClosedCount);
        Assert.Equal(28, general.Percent);
        Assert.Equal("28", general.PercentText);
    }

    [Fact]
    public async Task After_cancelling_and_undoing_every_ring_returns_to_zero_and_the_database_keeps_the_real_result()
    {
        using CancelRunFixture fixture = new();

        fixture.Dialog.CancelResponse = true;
        int closedBeforeCancel = 0;
        fixture.Dialog.WhileConfirmingWrite = () =>
        {
            closedBeforeCancel = fixture.Execution.RunProgress.ClosedCount;
            fixture.Execution.CancelCommand.Execute(null);
        };

        await fixture.RunAsync();

        Assert.True(closedBeforeCancel > 0, "la corrida debía llevar avance logrado antes de cancelar.");
        AssertAllRingsAtZero(fixture.Execution);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();

        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, batch.Status);
        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, execution.Status);

        PhaseExecution reading = await context.PhaseExecutions
            .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 1);
        PhaseExecution completing = await context.PhaseExecutions
            .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 2);

        Assert.Equal(PhaseStatus.COMPLETADA, reading.Status);
        Assert.Equal(PhaseStatus.CANCELADA, completing.Status);
    }

    [Fact]
    public async Task Stopping_here_in_a_running_corrida_keeps_the_progress_even_when_the_batch_cannot_be_closed()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(
            reports: reports,
            wrapBatches: real => new FailingCloseBatchService(real));

        int closedBeforeStop = 0;
        fixture.Dialog.StopResponse = true;
        reports.AfterFirstBuild = () =>
        {
            closedBeforeStop = fixture.Execution.RunProgress.ClosedCount;
            fixture.Execution.StopHereCommand.Execute(null);
        };

        await fixture.RunAsync();

        Assert.True(closedBeforeStop > 0, "la corrida debía llevar avance logrado antes de detenerse.");

        // S161: «Detener aquí» no reinicia el tablero; queda el avance alcanzado y la fase detenida marcada.
        RunProgress general = fixture.Execution.RunProgress;

        Assert.Equal(5, general.For(1).ClosedCount);
        Assert.Equal(8, general.For(2).ClosedCount);
        Assert.Equal(1, general.For(3).ClosedCount);
        Assert.Equal(14, general.ClosedCount);
        Assert.Equal(56, general.Percent);
        Assert.Equal("56", general.PercentText);
        Assert.Equal("Cancelada", fixture.Execution.Phases[2].StatusLabel);
        Assert.Contains("no se pudo dejar el lote", fixture.Execution.RunResultText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stopping_here_keeps_the_progress_and_the_batch_keeps_its_real_result()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.RunAsync();

        Assert.Equal(18, fixture.Execution.RunProgress.ClosedCount);

        fixture.Dialog.StopResponse = true;
        await InvokeAsync(fixture.Execution.StopHereCommand);

        // S161: el tablero se queda con el avance hasta donde llegó, con las fases 1 a 3 completas.
        RunProgress general = fixture.Execution.RunProgress;

        Assert.Equal(18, general.ClosedCount);
        Assert.Equal(72, general.Percent);
        Assert.Equal("72", general.PercentText);
        Assert.All(fixture.Execution.Phases.Take(3), phase => Assert.Equal(phase.Total, phase.ClosedCount));
        Assert.All(fixture.Execution.Phases.Skip(3), phase => Assert.Equal(0, phase.ClosedCount));

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();

        Assert.Equal(BatchStatus.TERMINADO_POR_ANALISTA, batch.Status);
        Assert.Equal(BatchStatus.TERMINADO_POR_ANALISTA, execution.Status);

        PhaseExecution phase3 = await context.PhaseExecutions
            .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 3);

        Assert.Equal(PhaseStatus.COMPLETADA, phase3.Status);
    }

    [Fact]
    public async Task Stopping_here_on_a_loaded_lot_keeps_the_progress_even_when_the_batch_cannot_be_closed()
    {
        using ExecutionPdfFixture fixture = new(wrapBatches: real => new FailingCloseBatchService(real));
        await fixture.RunAsync();

        Assert.Equal(18, fixture.Execution.RunProgress.ClosedCount);

        fixture.Dialog.StopResponse = true;
        await InvokeAsync(fixture.Execution.StopHereCommand);

        Assert.Equal(18, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal("72", fixture.Execution.RunProgress.PercentText);
        Assert.Contains("no se pudo dejar el lote", fixture.Execution.RunResultText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_the_email_run_completes_the_batch_the_rings_keep_the_progress()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, "completo@ejemplo.test");

        Assert.Equal(18, fixture.Execution.RunProgress.ClosedCount);

        Assert.True(await fixture.Execution.SendEmailsAsync());

        RunProgress general = fixture.Execution.RunProgress;

        Assert.Equal(5, general.For(1).ClosedCount);
        Assert.Equal(8, general.For(2).ClosedCount);
        Assert.Equal(5, general.For(3).ClosedCount);
        Assert.Equal(4, general.For(4).ClosedCount);
        Assert.Equal(4, general.For(4).Total);
        Assert.Equal(22, general.ClosedCount);
        Assert.Equal(88, general.Percent);
        Assert.Equal("88", general.PercentText);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.EmailPhase.StateLabel);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();

        // S145: el lote sigue abierto esperando la fase 5, que ahora corre sola al terminar el envío.
        Assert.Equal(BatchStatus.LISTO, batch.Status);
    }

    [Fact]
    public async Task Starting_a_new_run_after_completing_starts_from_zero_again()
    {
        using RunFixture fixture = CompletedRunFixture();

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(16, fixture.Execution.RunProgress.ClosedCount);

        int phase1WhileWriting = -1;
        int phase2WhileWriting = -1;
        fixture.Writer.WhileWriting = () =>
        {
            RunProgress live = fixture.Execution.RunProgress;

            phase1WhileWriting = live.For(1).ClosedCount;
            phase2WhileWriting = live.For(2).ClosedCount;
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(4, phase1WhileWriting);
        Assert.Equal(3, phase2WhileWriting);
        Assert.Equal(16, fixture.Execution.RunProgress.ClosedCount);
    }

    [Fact]
    public async Task Reopening_the_app_with_the_loaded_batch_shows_the_completed_phases_full()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.RunAsync();

        Assert.Equal(18, fixture.Execution.RunProgress.ClosedCount);

        // S130: al abrir la app un lote LISTO ya no se carga solo. Se comprueba que la pantalla nueva queda vacía.
        using ExecutionViewModel reopened = fixture.CreateReopenedScreen();
        await reopened.RefreshCommand.ExecuteAsync(null);

        Assert.False(reopened.HasBatch);

        // S130: un lote que necesita atención (LISTO_PARA_REANUDAR) sí se carga al abrir con sus fases completas.
        int executionId;

        using (AppDbContext context = fixture.Context())
        {
            executionId = (await context.BatchExecutions.SingleAsync()).Id;
        }

        BatchOperationResult attention = await fixture.Batches.SetStateAsync(
            executionId,
            BatchStatus.LISTO_PARA_REANUDAR);

        Assert.True(attention.Succeeded, attention.Detail);

        using ExecutionViewModel loaded = fixture.CreateReopenedScreen();
        await loaded.RefreshCommand.ExecuteAsync(null);

        Assert.True(loaded.HasBatch);

        // S97(1): las fases 1-3 quedaron COMPLETADA en la base: al reabrir se muestran con sus anillos llenos.
        RunProgress general = loaded.RunProgress;

        Assert.Equal(5, general.For(1).ClosedCount);
        Assert.Equal(8, general.For(2).ClosedCount);
        Assert.Equal(5, general.For(3).ClosedCount);
        Assert.Equal(18, general.ClosedCount);
        Assert.Equal(72, general.Percent);
        Assert.Equal("72", general.PercentText);
        Assert.Equal(5, loaded.Phases[0].ClosedCount);
        Assert.Equal("100", loaded.Phases[0].PercentText);
        Assert.Equal("Completada", loaded.Phases[0].StatusLabel);
        Assert.Equal("Completada", loaded.Phases[1].StatusLabel);
        Assert.Equal("Completada", loaded.Phases[2].StatusLabel);

        // Las fases que siguen pendientes quedan en cero.
        Assert.All(loaded.Phases.Skip(3), phase =>
        {
            Assert.Equal(0, phase.ClosedCount);
            Assert.Equal("0", phase.PercentText);
            Assert.All(phase.Steps, row =>
            {
                Assert.Equal(0, row.Percent);
                Assert.False(row.IsBarFull);
            });
        });
    }

    private static RunFixture CompletedRunFixture()
    {
        RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            []);

        return fixture;
    }

    private static void AssertAllRingsAtZero(ExecutionViewModel screen)
    {
        RunProgress general = screen.RunProgress;

        Assert.Equal(0, general.ClosedCount);
        Assert.Equal(0, general.Percent);
        Assert.Equal("0", general.PercentText);
        Assert.Empty(general.OmittedPhases);

        foreach (ExecutionPhaseItem phase in screen.Phases)
        {
            Assert.Equal(0, phase.ClosedCount);
            Assert.Equal(0, phase.OmittedCount);
            Assert.Equal(0, phase.Progress.Percent);
            Assert.Equal("0", phase.PercentText);
            Assert.All(phase.Steps, row =>
            {
                Assert.Equal(0, row.Percent);
                Assert.False(row.IsBarFull);
                Assert.Equal(PhaseStepState.Pending, row.State);
            });
        }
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

/// <summary>Doble del servicio de lotes que conserva todo y hace fallar el cierre de la ejecución.</summary>
internal sealed class FailingCloseBatchService(IBatchService inner) : IBatchService
{
    public Task<BatchOperationResult<BatchCreated>> CreateAsync(
        BatchCreationRequest request,
        CancellationToken cancellationToken = default) =>
        inner.CreateAsync(request, cancellationToken);

    public Task<BatchOperationResult<ExecutionAppended>> StartExecutionAsync(
        int executionId,
        CancellationToken cancellationToken = default) =>
        inner.StartExecutionAsync(executionId, cancellationToken);

    public Task<BatchOperationResult<ExecutionAppended>> ResumeAsync(
        int batchId,
        CancellationToken cancellationToken = default) =>
        inner.ResumeAsync(batchId, cancellationToken);

    public Task<BatchOperationResult> CloseExecutionAsync(
        int executionId,
        BatchStatus terminalStatus,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(BatchOperationResult.Failed(
            BatchOutcome.StorageUnavailable,
            "la base local no respondió"));

    public Task<BatchOperationResult> SetStateAsync(
        int executionId,
        BatchStatus status,
        CancellationToken cancellationToken = default) =>
        inner.SetStateAsync(executionId, status, cancellationToken);

    public Task<BatchOperationResult> SetPlanillaRestorePointAsync(
        int executionId,
        string planillaPath,
        string backupPath,
        CancellationToken cancellationToken = default) =>
        inner.SetPlanillaRestorePointAsync(executionId, planillaPath, backupPath, cancellationToken);
}
