using System.IO;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.History;
using FonPrebel.Tests.Logging;
using FonPrebel.Tests.Presentation;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// S131 (spec 0.46), T76, T79 y T80: los anillos vuelven a 0 en cuanto una corrida termina su ciclo —informe
/// generado, «Cancelar y deshacer» y «Detener aquí»— y no se repinta la última corrida guardada al abrir sin lote
/// activo; el lote que se mostró no es el actual, así que el play abre uno nuevo. La fase 5 se ve llenarse mientras
/// se genera el informe y llega al 100 % antes de que el ciclo se reinicie. El informe tiene dos hojas y ninguna
/// «Fases» (T79).
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionReportRingTests
{
    /// <summary>
    /// S131(2) y T76: sin lote activo —el último quedó COMPLETADO en la base— las cinco fases quedan en el estado
    /// neutro de forma uniforme, ninguna acción se activa por ese lote y el play abre un lote nuevo sin tocar el
    /// guardado.
    /// </summary>
    [Fact]
    public async Task S131_without_an_active_batch_the_rings_are_zero_and_the_play_opens_a_new_batch()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.RunAsync();

        string firstCode;
        int executionId;

        using (AppDbContext context = fixture.Context())
        {
            firstCode = (await context.Batches.SingleAsync()).Code;
            executionId = (await context.BatchExecutions.SingleAsync()).Id;
        }

        BatchOperationResult closed = await fixture.Batches.CloseExecutionAsync(executionId, BatchStatus.COMPLETADO);

        Assert.True(closed.Succeeded, closed.Detail);

        using ExecutionViewModel reopened = fixture.CreateReopenedScreen();
        await reopened.RefreshCommand.ExecuteAsync(null);

        // S131(2): sin lote activo los cinco anillos quedan en 0 y las fases en «Sin lote», todas por igual.
        Assert.False(reopened.HasBatch);
        Assert.Equal(0, reopened.RunProgress.ClosedCount);
        Assert.Equal(0, reopened.RunProgress.Percent);
        Assert.Equal("0", reopened.RunProgress.PercentText);
        Assert.All(reopened.Phases, phase =>
        {
            Assert.Equal(0, phase.ClosedCount);
            Assert.Equal("0", phase.PercentText);
            Assert.Equal(ExecutionLabels.NoBatchStatus, phase.StatusLabel);
            Assert.All(phase.Steps, step => Assert.Equal(PhaseStepState.Pending, step.State));
        });

        // T76: el lote mostrado no es el actual; el play no envía correos ni continúa su ciclo.
        Assert.False(reopened.HasAdvancedBatch);
        Assert.False(reopened.IsReportAvailable);
        Assert.False(reopened.IsAwaitingSend);
        Assert.False(reopened.OffersRetryFailed);
        Assert.Equal(0, fixture.EmailBrowser.SendCalls);
        Assert.Equal(ExecutionNotices.StartActionLegend, reopened.PlayLegend);
        Assert.True(reopened.PrimaryActionIsEnabled);

        await reopened.PrimaryActionCommand.ExecuteAsync(null);

        using (AppDbContext context = fixture.Context())
        {
            Batch[] batches = await context.Batches.OrderBy(batch => batch.Id).ToArrayAsync();

            // T76(4): el play creó un lote nuevo y no tocó el completado.
            Assert.Equal(2, batches.Length);
            Assert.Equal(firstCode, batches[0].Code);
            Assert.Equal(BatchStatus.COMPLETADO, batches[0].Status);
            Assert.NotEqual(firstCode, batches[1].Code);
        }

        Assert.Equal(0, fixture.EmailBrowser.SendCalls);
    }

    /// <summary>
    /// S131(3): un lote cargado con corrida reanudable sigue mostrando el avance que la base guardó en sus fases.
    /// </summary>
    [Fact]
    public async Task S131_a_loaded_batch_that_still_needs_work_keeps_showing_its_progress()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.RunAsync();

        int executionId;

        using (AppDbContext context = fixture.Context())
        {
            executionId = (await context.BatchExecutions.SingleAsync()).Id;
        }

        BatchOperationResult attention = await fixture.Batches
            .SetStateAsync(executionId, BatchStatus.LISTO_PARA_REANUDAR);

        Assert.True(attention.Succeeded, attention.Detail);

        using ExecutionViewModel loaded = fixture.CreateReopenedScreen();
        await loaded.RefreshCommand.ExecuteAsync(null);

        Assert.True(loaded.HasBatch);
        Assert.Equal(18, loaded.RunProgress.ClosedCount);
        Assert.Equal(72, loaded.RunProgress.Percent);
        Assert.Equal(5, loaded.Phases[0].ClosedCount);
        Assert.Equal(8, loaded.Phases[1].ClosedCount);
    }

    /// <summary>
    /// S131 y T77: al generar el informe desde Ejecución el lote se suelta igual que en las dos paradas del
    /// analista —el play vuelve a ofrecer «Iniciar proceso» y los anillos quedan en 0—, sin perder el informe, que
    /// sigue escrito en la carpeta del lote y disponible en «Historial y reportes».
    /// </summary>
    [Fact]
    public async Task S131_after_the_report_the_lot_is_released_and_the_play_offers_a_new_run()
    {
        using ExecutionPdfFixture fixture = new();
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, "completo@ejemplo.test");
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(ExecutionViewModel.ReportActionLegend, fixture.Execution.PlayLegend);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        // El lote se soltó: el play ofrece un lote nuevo, no otra vez el informe del mismo lote.
        Assert.False(fixture.Execution.IsReportAvailable);
        Assert.False(fixture.Execution.CanGenerateReport);
        Assert.False(fixture.Execution.HasAdvancedBatch);
        Assert.False(fixture.Execution.IsAwaitingSend);
        Assert.False(fixture.Execution.OffersRetryFailed);
        // S134 (spec 0.47): con la corrida terminada el play queda azul y ofrece «Nueva ejecución».
        Assert.True(fixture.Execution.IsNewRunOffered);
        Assert.Equal(ExecutionNotices.NewRunActionLegend, fixture.Execution.PlayLegend);
        Assert.Equal(ExecutionNotices.NewRunActionLegend, fixture.Execution.PrimaryActionAutomationName);
        Assert.True(fixture.Execution.PrimaryActionCommand.CanExecute(null));

        // Los anillos vuelven a 0 y el resultado queda dicho en pantalla, en la base y en el archivo.
        Assert.Equal(0, fixture.Execution.RunProgress.ClosedCount);
        Assert.All(fixture.Execution.Phases, phase =>
        {
            Assert.Equal(0, phase.ClosedCount);
            Assert.Equal(ExecutionLabels.NoBatchStatus, phase.StatusLabel);
        });
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReportPhase.StateLabel);

        string reportPath = Path.Combine(
            fixture.PeriodFolder,
            fixture.BatchCode,
            $"Informe de notificaciones {fixture.BatchCode}.xlsx");

        Assert.True(File.Exists(reportPath), $"El informe debía quedar escrito en {reportPath}.");

        using AppDbContext context = fixture.Context();

        Assert.Equal(BatchStatus.COMPLETADO, (await context.Batches.SingleAsync()).Status);
    }

    /// <summary>
    /// S131 y T80: con la fase 4 terminada el play ofrece el informe y la fase 5 se ve llenarse —sus tres
    /// subprocesos: armar las tablas, escribir el Excel y cerrar el lote—, llega al 100 % y la vista tiene su turno
    /// para pintar el anillo lleno antes de que el ciclo se reinicie. Al terminar los cinco anillos quedan en 0.
    /// </summary>
    [Fact]
    public async Task T80_the_phase_five_ring_fills_while_the_report_is_generated_and_is_complete_before_the_reset()
    {
        using ExecutionPdfFixture fixture = await CompletedEmailFixtureAsync();
        StubNotificationReportService report = new() { HoldGeneration = true };
        using ExecutionViewModel screen = await ReopenWithReportAsync(fixture, report);

        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.True(screen.IsReportAvailable);
        Assert.Equal(ExecutionViewModel.ReportActionLegend, screen.PlayLegend);
        Assert.Equal(22, screen.RunProgress.ClosedCount);

        RenderTurnProbe probe = new(screen);
        Task running = Task.Run(async () =>
        {
            SynchronizationContext.SetSynchronizationContext(probe);

            await screen.PrimaryActionCommand.ExecuteAsync(null).ConfigureAwait(false);
        });

        Assert.True(report.Entered.Wait(TimeSpan.FromSeconds(15)), "El informe no empezó a generarse a tiempo.");

        // Mientras se genera el informe la fase 5 ya cerró su primera parte: «arma las dos tablas» (1 de 3).
        PhaseProgress writing = screen.RunProgress.For(5);

        Assert.Equal(1, writing.ClosedCount);
        Assert.Equal(PhaseSubprocess.Phase5BuildsReportTables, writing.LastClosed);
        Assert.Equal("33,3", screen.Phases[4].PercentText);
        Assert.Equal(23, screen.RunProgress.ClosedCount);

        report.Release.Set();
        await running;

        // La fase 5 llegó al 100 % (3 de 3, terminada, 25 de 25 de la corrida) y hubo un turno de vista con los
        // anillos todavía cargados, antes de que el ciclo los reiniciara.
        Assert.Contains(probe.Turns, turn => turn is { PhaseFiveClosed: 3, PhaseFiveFinished: true, RunClosed: 25 });
        AssertBoardAtRest(screen);
    }

    /// <summary>S131 y T80: «Cancelar y deshacer» en una corrida viva deja los cinco anillos en 0.</summary>
    [Fact]
    public async Task T80_cancelling_and_undoing_a_running_run_leaves_the_five_rings_at_zero()
    {
        using CancelRunFixture fixture = new();
        fixture.Dialog.CancelResponse = true;
        fixture.Dialog.WhileConfirmingWrite = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        AssertBoardAtRest(fixture.Execution);
    }

    /// <summary>S131 y T80: «Detener aquí» en una corrida viva deja los cinco anillos en 0.</summary>
    [Fact]
    public async Task T80_stopping_here_a_running_run_leaves_the_five_rings_at_zero()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports);
        fixture.Dialog.StopResponse = true;
        reports.AfterFirstBuild = () => fixture.Execution.StopHereCommand.Execute(null);

        await fixture.RunAsync();

        AssertBoardAtRest(fixture.Execution);
    }

    /// <summary>S131 y T80: «Cancelar y deshacer» y «Detener aquí» sobre el lote cargado dejan los anillos en 0.</summary>
    [Fact]
    public async Task T80_the_two_stops_on_a_loaded_lot_leave_the_five_rings_at_zero()
    {
        using ExecutionPdfFixture cancelled = new();
        await cancelled.RunAsync();
        cancelled.Dialog.Response = true;
        await cancelled.Execution.CancelCommand.ExecuteAsync(null);

        AssertBoardAtRest(cancelled.Execution);

        using ExecutionPdfFixture stopped = new();
        await stopped.RunAsync();
        stopped.Dialog.StopResponse = true;
        await stopped.Execution.StopHereCommand.ExecuteAsync(null);

        AssertBoardAtRest(stopped.Execution);
    }

    /// <summary>Corrida con el envío terminado: el lote queda COMPLETADO y la fase 5 es lo que sigue.</summary>
    private static async Task<ExecutionPdfFixture> CompletedEmailFixtureAsync()
    {
        ExecutionPdfFixture fixture = new();
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, "completo@ejemplo.test");
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);
        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.EmailBrowser.SendCalls);

        return fixture;
    }

    /// <summary>Pantalla nueva sobre la base del fixture, con el informe que la prueba necesite y el lote cargado.</summary>
    private static async Task<ExecutionViewModel> ReopenWithReportAsync(
        ExecutionPdfFixture fixture,
        INotificationReportService report)
    {
        int batchId;

        using (AppDbContext context = fixture.Context())
        {
            batchId = await context.Batches.OrderBy(batch => batch.Id).Select(batch => batch.Id).LastAsync();
        }

        return new ExecutionViewModel(
            fixture.Gate,
            stateQuery: new CompletedBatchQuery(fixture.State, batchId),
            configurationStore: fixture.Store,
            workbookReader: fixture.Reader,
            fillCalculator: fixture.Calculator,
            workbookWriter: fixture.Writer,
            confirmationDialog: fixture.Dialog,
            batchService: fixture.Batches,
            fingerprintService: new UnusedFingerprints(),
            phaseExecutionService: new UnusedPhases(),
            pdfReportBuilder: fixture.Reports,
            recipientService: fixture.Recipients,
            paths: fixture.Paths,
            emailSender: fixture.EmailSender,
            emailSettings: fixture.EmailStore,
            outlookSession: fixture.EmailSession,
            notificationReportService: report);
    }

    /// <summary>S131: los cinco anillos en 0, los subprocesos pendientes y el play sin ofrecer el lote cerrado.</summary>
    private static void AssertBoardAtRest(ExecutionViewModel screen)
    {
        RunProgress general = screen.RunProgress;

        Assert.Equal(0, general.ClosedCount);
        Assert.Equal("0", general.PercentText);
        Assert.All(general.Phases, phase => Assert.Equal(0, phase.ClosedCount));
        Assert.Equal(5, screen.Phases.Count);
        Assert.All(screen.Phases, phase =>
        {
            Assert.Equal(0, phase.ClosedCount);
            Assert.Equal("0", phase.PercentText);
            Assert.Equal(ExecutionLabels.NoBatchStatus, phase.StatusLabel);
            Assert.All(phase.Steps, row => Assert.Equal(PhaseStepState.Pending, row.State));
        });
        Assert.False(screen.IsReportAvailable);
        Assert.False(screen.IsAwaitingSend);
        Assert.False(screen.HasAdvancedBatch);
    }
}

/// <summary>Ofrece como lote activo el lote del fixture aunque ya esté COMPLETADO, para volver a abrir su fase 5.</summary>
internal sealed class CompletedBatchQuery(IBatchStateQuery inner, int batchId) : IBatchStateQuery
{
    public Task<BatchStateSnapshot?> GetBatchAsync(int id, CancellationToken cancellationToken = default) =>
        inner.GetBatchAsync(id, cancellationToken);

    public Task<BatchStateSnapshot?> GetActiveBatchAsync(CancellationToken cancellationToken = default) =>
        inner.GetBatchAsync(batchId, cancellationToken);

    public Task<IReadOnlyList<BatchSummary>> ListBatchesAsync(CancellationToken cancellationToken = default) =>
        inner.ListBatchesAsync(cancellationToken);

    public Task<RecoverableExecution?> FindResumableAsync(CancellationToken cancellationToken = default) =>
        inner.FindResumableAsync(cancellationToken);

    public Task<PlanillaRestorePoint?> FindPlanillaRestoreAsync(
        int executionId,
        CancellationToken cancellationToken = default) =>
        inner.FindPlanillaRestoreAsync(executionId, cancellationToken);
}

/// <summary>
/// T80: contexto de turno de mentira. Cada vez que la pantalla cede el turno —lo que la vista necesita para
/// repintar el anillo— anota cómo estaban la fase 5 y la corrida en ese instante y sigue en el pool.
/// </summary>
internal sealed class RenderTurnProbe(ExecutionViewModel screen) : SynchronizationContext
{
    private readonly List<(int PhaseFiveClosed, bool PhaseFiveFinished, int RunClosed)> _turns = [];

    internal IReadOnlyList<(int PhaseFiveClosed, bool PhaseFiveFinished, int RunClosed)> Turns
    {
        get
        {
            lock (_turns)
            {
                return [.. _turns];
            }
        }
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        PhaseProgress phaseFive = screen.RunProgress.For(5);

        lock (_turns)
        {
            _turns.Add((phaseFive.ClosedCount, phaseFive.IsFinished, screen.RunProgress.ClosedCount));
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            SynchronizationContext? previous = Current;
            SynchronizationContext.SetSynchronizationContext(this);

            try
            {
                d(state);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
            }
        });
    }
}

