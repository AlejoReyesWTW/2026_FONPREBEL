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
/// S89 (spec 0.38, §2.24): terminada una corrida —bien, con advertencia, con error, detenida por el analista o
/// cancelada— los anillos, porcentajes y contadores de fases de la pantalla Ejecución vuelven a 0, mientras la
/// base conserva el resultado real del lote. Al reabrir la aplicación con el lote cargado tampoco se repinta el
/// avance viejo en los anillos.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionProgressResetsTests
{
    [Fact]
    public async Task After_a_completed_run_without_warning_every_ring_and_counter_returns_to_zero()
    {
        using RunFixture fixture = CompletedRunFixture();

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        AssertAllRingsAtZero(fixture.Execution);
    }

    [Fact]
    public async Task After_a_completed_run_with_a_warning_that_a_retiree_has_no_document_every_ring_returns_to_zero()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.RunAsync();

        Assert.Contains("quedó sin documento", fixture.Execution.PdfOutcomeText, StringComparison.Ordinal);
        AssertAllRingsAtZero(fixture.Execution);
    }

    [Fact]
    public async Task After_a_failed_run_every_ring_and_counter_returns_to_zero()
    {
        using RunFixture fixture = CompletedRunFixture();
        fixture.Writer.Failure = new WorkbookWriteException("la verificación posterior no coincidió");

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(RunPhaseItem.FailedState, fixture.Execution.CompletePhase.StateLabel);
        AssertAllRingsAtZero(fixture.Execution);
    }

    [Fact]
    public async Task After_cancelling_and_undoing_every_ring_returns_to_zero_and_the_database_keeps_the_real_result()
    {
        using CancelRunFixture fixture = new();

        fixture.Dialog.CancelResponse = true;
        fixture.Dialog.WhileConfirmingWrite = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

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
    public async Task Stopping_here_returns_the_rings_to_zero_and_the_batch_keeps_its_real_result()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.RunAsync();

        fixture.Dialog.StopResponse = true;
        await InvokeAsync(fixture.Execution.StopHereCommand);

        AssertAllRingsAtZero(fixture.Execution);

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
    public async Task After_the_email_run_completes_the_batch_the_rings_return_to_zero()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, "completo@ejemplo.test");

        Assert.True(await fixture.Execution.SendEmailsAsync());

        AssertAllRingsAtZero(fixture.Execution);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();

        Assert.Equal(BatchStatus.COMPLETADO, batch.Status);
    }

    [Fact]
    public async Task Reopening_the_app_with_the_loaded_batch_does_not_repaint_old_progress_in_the_rings()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.RunAsync();

        using ExecutionViewModel reopened = fixture.CreateReopenedScreen();
        await reopened.RefreshCommand.ExecuteAsync(null);

        Assert.True(reopened.HasBatch);
        AssertAllRingsAtZero(reopened);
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
