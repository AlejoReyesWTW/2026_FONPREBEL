using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views.Shared;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// T3 y Anexo F.10: la corrida que murió deja su lote en <c>EJECUTANDO</c> y hasta hoy eso dejaba el play muerto
/// para siempre. La pantalla tiene que detectarlo al abrir, ofrecer las dos salidas —reanudar validando las huellas
/// o cancelar— y dejar el play disponible después de cualquiera de las dos.
/// </summary>
/// <remarks>
/// Todo se afirma sobre la base SQLite real y sobre la superficie pública de la pantalla: el estado se relee con un
/// contexto nuevo, no con una propiedad que la corrida dejó en memoria.
/// </remarks>
public sealed class StaleExecutionTests
{
    /// <summary>
    /// El lote que quedó en ejecución se detecta al leer el estado y la pantalla ofrece las dos salidas en lugar de
    /// dejar el play inerte. El play no arranca sobre un lote que todavía dice estar corriendo, y explica por qué.
    /// </summary>
    [Fact]
    public async Task A_batch_left_running_offers_the_two_exits_instead_of_a_dead_play()
    {
        using StaleExecutionFixture fixture = new();
        StuckRun run = await fixture.SeedStuckRunAsync();
        fixture.Gate.Report(true);

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        // La pantalla ve la corrida interrumpida y dice qué pasó y dónde se detuvo.
        Assert.True(fixture.Execution.HasInterruptedExecution);
        Assert.Contains(run.Code, fixture.Execution.InterruptedExecutionText, StringComparison.Ordinal);
        Assert.Contains("En ejecución", fixture.Execution.InterruptedExecutionText, StringComparison.Ordinal);
        Assert.Contains(
            ExecutionLabels.PhaseName(3),
            fixture.Execution.InterruptedExecutionText,
            StringComparison.Ordinal);

        // Las dos salidas del Anexo F.10 están disponibles: reanudar y cancelar.
        Assert.True(fixture.Execution.ShowsInterruptedActions);
        Assert.True(fixture.Execution.CanResumeInterrupted);
        Assert.True(fixture.Execution.ResumeCommand.CanExecute(null));
        Assert.True(fixture.Execution.CanCancelInterrupted);
        Assert.True(fixture.Execution.CancelInterruptedCommand.CanExecute(null));

        // Nada está corriendo en esta sesión: la corrida que dejó ese estado ya no existe.
        Assert.False(fixture.Execution.IsBatchRunning);

        // El play no arranca sobre ese lote, pero no queda inerte: el tooltip nombra el lote y las dos salidas.
        Assert.False(fixture.Execution.CanStart);
        Assert.False(fixture.Execution.StartCommand.CanExecute(null));
        Assert.Contains(run.Code, fixture.Execution.StartToolTip, StringComparison.Ordinal);
        Assert.DoesNotContain(
            ExecutionViewModel.IncompleteConfigurationWarning,
            fixture.Execution.StartToolTip,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Reanudar valida las huellas de los dos insumos como manda el Anexo F.10 y deja el lote listo sin reiniciar lo
    /// que ya estaba hecho: la fase completada sigue completada con su conteo y sus horas, y la corrida continúa
    /// desde la primera fase pendiente. El play vuelve.
    /// </summary>
    [Fact]
    public async Task Resuming_a_batch_left_running_validates_the_fingerprints_and_keeps_the_completed_phases()
    {
        using StaleExecutionFixture fixture = new();
        StuckRun run = await fixture.SeedStuckRunAsync();
        fixture.Gate.Report(true);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        PhaseRow phase1Before = (await fixture.ReadPhasesAsync(run.ExecutionId))[0];

        // La salida de reanudar se ofrece sobre la corrida interrumpida.
        Assert.True(fixture.Execution.HasInterruptedExecution);
        Assert.True(fixture.Execution.CanResumeInterrupted);

        await fixture.Execution.ResumeCommand.ExecuteAsync(null);

        using AppDbContext context = fixture.Context();

        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();

        // Validar no crea otra ejecución ni otro lote: el lote queda listo para reanudar (Anexo F.7).
        Assert.Equal(BatchStatus.LISTO_PARA_REANUDAR, batch.Status);
        Assert.Equal(BatchStatus.LISTO_PARA_REANUDAR, execution.Status);
        Assert.Single(await context.Batches.ToListAsync());
        Assert.Single(await context.BatchExecutions.ToListAsync());

        PhaseRow[] phases = await fixture.ReadPhasesAsync(run.ExecutionId);

        // Lo válido se conserva: la fase completada no se reinicia (Anexo F.6 y F.9).
        Assert.Equal(PhaseStatus.COMPLETADA, phases[0].Status);
        Assert.Equal(1167, phases[0].ProcessedCount);
        Assert.Equal(1167, phases[0].TotalCount);
        Assert.Equal(phase1Before.FinishedAtUtc, phases[0].FinishedAtUtc);
        Assert.Null(phases[0].LastErrorCode);

        Assert.Equal(PhaseStatus.COMPLETADA, phases[1].Status);
        Assert.Equal(120, phases[1].ProcessedCount);
        Assert.Equal(127, phases[1].TotalCount);

        // La corrida continúa desde el primer punto pendiente: la fase 3 no se tocó.
        Assert.All(phases.Where(phase => phase.Phase >= 3), phase =>
        {
            Assert.Equal(PhaseStatus.PENDIENTE, phase.Status);
            Assert.Null(phase.FinishedAtUtc);
        });

        // La pantalla deja de ofrecer las salidas y el play queda disponible otra vez.
        Assert.False(fixture.Execution.HasInterruptedExecution);
        Assert.False(fixture.Execution.ShowsInterruptedActions);
        Assert.True(fixture.Execution.CanStart);
        Assert.True(fixture.Execution.StartCommand.CanExecute(null));
        Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, fixture.Execution.ActionState);

        // El lote se sigue ofreciendo para reanudar, en la misma ejecución.
        RecoverableExecution? resumable = await fixture.State.FindResumableAsync();

        Assert.NotNull(resumable);
        Assert.Equal(run.ExecutionId, resumable!.ExecutionId);
        Assert.Equal(BatchStatus.LISTO_PARA_REANUDAR, resumable.Status);

        // S97: el lote cargado conserva su estado persistido y las fases que quedaron COMPLETADA —la 1 y la 2—
        // muestran su anillo y su contador llenos; las que siguen pendientes quedan en cero.
        Assert.Equal("Completada", fixture.Execution.Phases[0].StatusLabel);
        Assert.Equal("Completada", fixture.Execution.Phases[1].StatusLabel);
        Assert.Equal(5, fixture.Execution.Phases[0].ClosedCount);
        Assert.Equal(8, fixture.Execution.Phases[1].ClosedCount);
        Assert.Equal(13, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal(52, fixture.Execution.RunProgress.Percent);
        Assert.All(fixture.Execution.Phases.Skip(2), phase => Assert.Equal(0, phase.ClosedCount));
    }

    /// <summary>
    /// Cancelar pregunta primero en un modal y, al confirmar, deja el lote en el mismo estado que el botón de
    /// cancelar de una corrida viva —<c>CANCELADO_POR_ANALISTA</c>—, cierra la fase donde se detuvo con su motivo y
    /// no toca lo que ya estaba completado. El play vuelve y el lote no se ofrece para reanudar.
    /// </summary>
    [Fact]
    public async Task Cancelling_a_batch_left_running_discards_it_as_the_analyst_cancelled_batch()
    {
        using StaleExecutionFixture fixture = new();
        StuckRun run = await fixture.SeedStuckRunAsync();
        fixture.Gate.Report(true);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        PhaseRow[] before = await fixture.ReadPhasesAsync(run.ExecutionId);
        fixture.Dialog.InterruptedResponse = true;

        await fixture.Execution.CancelInterruptedCommand.ExecuteAsync(null);

        // §2.27 regla 1: primero el modal, y dice qué se hace con el lote.
        Assert.Equal(1, fixture.Dialog.InterruptedRequests);
        Assert.Equal(InterruptedNotices.CancelConfirmationTitle, fixture.Dialog.LastInterruptedTitle);
        Assert.Contains(run.Code, fixture.Dialog.LastInterruptedMessage, StringComparison.Ordinal);
        Assert.Contains("CANCELADO_POR_ANALISTA", fixture.Dialog.LastInterruptedMessage, StringComparison.Ordinal);
        Assert.Contains("no borra archivos", fixture.Dialog.LastInterruptedMessage, StringComparison.Ordinal);

        using AppDbContext context = fixture.Context();

        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();

        // §2.27 reglas 2 y 3: el estado es el mismo que usa el botón de cancelar de una corrida viva.
        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, batch.Status);
        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, execution.Status);
        Assert.NotNull(execution.FinishedAtUtc);

        PhaseRow[] phases = await fixture.ReadPhasesAsync(run.ExecutionId);

        // Lo que ya estaba completado no se reescribe: el historial se conserva.
        Assert.Equal(PhaseStatus.COMPLETADA, phases[0].Status);
        Assert.Equal(before[0].ProcessedCount, phases[0].ProcessedCount);
        Assert.Equal(before[0].FinishedAtUtc, phases[0].FinishedAtUtc);
        Assert.Equal(PhaseStatus.COMPLETADA, phases[1].Status);
        Assert.Equal(before[1].ProcessedCount, phases[1].ProcessedCount);

        // La fase donde la corrida se detuvo queda cerrada como cancelada, con su código y su motivo.
        Assert.Equal(PhaseStatus.CANCELADA, phases[2].Status);
        Assert.Equal(PhaseStatus.PENDIENTE, before[2].Status);
        Assert.Equal("CANCELADO_POR_ANALISTA", phases[2].LastErrorCode);
        Assert.Equal(
            FonPrebel.Application.Services.InterruptedExecutionService.CancelReasonNotStarted,
            phases[2].LastErrorMessage);
        Assert.NotNull(phases[2].FinishedAtUtc);

        Assert.All(phases.Where(phase => phase.Phase >= 4), phase =>
            Assert.Equal(PhaseStatus.PENDIENTE, phase.Status));

        // §2.27 regla 3: el lote descartado no es trabajo pendiente y no se ofrece para reanudar.
        Assert.Null(await fixture.State.GetActiveBatchAsync());
        Assert.Null(await fixture.State.FindResumableAsync());

        // Ya no hay nada que resolver y el play vuelve para una corrida nueva.
        Assert.False(fixture.Execution.HasInterruptedExecution);
        Assert.False(fixture.Execution.ShowsInterruptedActions);
        Assert.False(fixture.Execution.HasBatch);
        Assert.True(fixture.Execution.CanStart);
        Assert.True(fixture.Execution.StartCommand.CanExecute(null));
        Assert.Contains("cancelada por el analista", fixture.Execution.NoticeText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Cerrar el modal sin confirmar deja la corrida interrumpida como estaba: el lote sigue en ejecución y las dos
    /// salidas siguen a la vista. No hay cancelación silenciosa.
    /// </summary>
    [Fact]
    public async Task Closing_the_modal_does_not_cancel_the_batch_left_running()
    {
        using StaleExecutionFixture fixture = new();
        StuckRun run = await fixture.SeedStuckRunAsync();
        fixture.Gate.Report(true);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        fixture.Dialog.InterruptedResponse = false;

        await fixture.Execution.CancelInterruptedCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.Dialog.InterruptedRequests);

        using AppDbContext context = fixture.Context();

        Assert.Equal(BatchStatus.EJECUTANDO, (await context.Batches.SingleAsync()).Status);
        Assert.Equal(BatchStatus.EJECUTANDO, (await context.BatchExecutions.SingleAsync()).Status);
        Assert.All(
            await fixture.ReadPhasesAsync(run.ExecutionId),
            phase => Assert.NotEqual(PhaseStatus.CANCELADA, phase.Status));

        // La pantalla sigue ofreciendo resolverlo: no se quedó muda ni dio el lote por cancelado.
        Assert.True(fixture.Execution.HasInterruptedExecution);
        Assert.True(fixture.Execution.ShowsInterruptedActions);
        Assert.False(fixture.Execution.CanStart);
    }

    /// <summary>
    /// Una corrida viva en esta sesión no es una corrida interrumpida: mientras escribe, el estado guardado dice
    /// <c>EJECUTANDO</c> y la pantalla no ofrece rescatar nada. Cuando la corrida termina, el lote se cierra
    /// abierto esperando el envío (§2.30 r14), así que tampoco queda como corrida interrumpida.
    /// </summary>
    [Fact]
    public async Task A_run_alive_in_this_session_is_not_mistaken_for_an_interrupted_one()
    {
        using StaleExecutionFixture fixture = new();

        bool staleWhileWriting = true;
        int liveExecutionId = 0;
        string liveBatchCode = string.Empty;
        IReadOnlyList<PhaseStatus> phasesWhileWriting = [];

        fixture.Writer.WhileWriting = () =>
        {
            (liveExecutionId, liveBatchCode, staleWhileWriting, phasesWhileWriting) = Task.Run(async () =>
            {
                int id = await fixture.ReadSingleExecutionIdAsync();

                await fixture.Execution.RefreshCommand.ExecuteAsync(null);

                return (id, fixture.Execution.BatchCode, fixture.Execution.HasInterruptedExecution, await StatusesAsync(fixture, id));
            }).GetAwaiter().GetResult();
        };

        await fixture.RunAsync();

        // La corrida estaba viva cuando se leyó el estado: nada que rescatar.
        Assert.NotEqual(0, liveExecutionId);
        Assert.False(staleWhileWriting, "una corrida viva en esta sesión no es una corrida interrumpida.");
        Assert.False(fixture.Execution.HasInterruptedExecution);
        Assert.False(fixture.Execution.ShowsInterruptedActions);
        Assert.Contains(PhaseStatus.EN_EJECUCION, phasesWhileWriting);

        // La corrida terminó la fase 3 y el lote queda abierto esperando el envío (§2.30 r14, T13), así que tampoco
        // hay nada que rescatar y el play queda libre para una corrida nueva.
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.HasInterruptedExecution);
        Assert.False(fixture.Execution.ShowsInterruptedActions);
        Assert.True(fixture.Execution.HasBatch);
        Assert.True(fixture.Execution.CanStart);

        using AppDbContext context = fixture.Context();

        Assert.Equal(BatchStatus.LISTO, (await context.Batches.SingleAsync()).Status);
        Assert.Equal(liveBatchCode, (await context.Batches.SingleAsync()).Code);
    }

    private static async Task<IReadOnlyList<PhaseStatus>> StatusesAsync(StaleExecutionFixture fixture, int executionId) =>
        (await fixture.ReadPhasesAsync(executionId)).Select(phase => phase.Status).ToArray();

    /// <summary>
    /// Lo que ya funcionaba sigue igual: un lote que no está ejecutándose no es una corrida interrumpida. No hay
    /// tarjeta de rescate, el play arranca y el botón de cancelar de una corrida viva sigue apagado sin modal.
    /// </summary>
    [Fact]
    public async Task A_batch_that_is_not_running_is_not_treated_as_an_interrupted_one()
    {
        using StaleExecutionFixture fixture = new();
        StuckRun run = await fixture.SeedStuckRunAsync();
        fixture.Gate.Report(true);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        // El analista valida la recuperación: el lote deja de estar en ejecución y queda listo para reanudar.
        await fixture.Execution.ResumeCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.HasInterruptedExecution);
        Assert.False(fixture.Execution.ShowsInterruptedActions);
        Assert.False(fixture.Execution.CancelInterruptedCommand.CanExecute(null));

        // El play vuelve y el lote se sigue mostrando con su código.
        Assert.True(fixture.Execution.CanStart);
        Assert.Equal(run.Code, fixture.Execution.BatchCode);
        Assert.Equal("Listo para reanudar", fixture.Execution.BatchStatusText);

        // El botón de cancelar de una corrida viva no aparece ni pide ningún modal: no hay nada corriendo.
        Assert.False(fixture.Execution.ShowsCancelAction);
        Assert.False(fixture.Execution.CancelCommand.CanExecute(null));
        Assert.Equal(0, fixture.Dialog.CancelRequests);
    }

    /// <summary>
    /// La tarjeta que ofrece las dos salidas está en la pantalla y sus dos botones están cableados a las acciones
    /// reales: reanudar y cancelar. Sin eso, el analista no tendría por dónde salir aunque la detección funcione.
    /// </summary>
    [Fact]
    public void The_execution_screen_shows_the_two_exits_of_an_interrupted_run()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel viewModel = new(new ConfigurationReadinessGate());
            InterruptedRunPanel panel = new() { DataContext = viewModel };

            panel.Measure(new Size(960, double.PositiveInfinity));
            panel.Arrange(new Rect(0, 0, 960, panel.DesiredSize.Height));
            panel.UpdateLayout();

            Wpf.Ui.Controls.Button resume = Assert.IsType<Wpf.Ui.Controls.Button>(
                panel.FindName("InterruptedResumeButton"));
            Wpf.Ui.Controls.Button cancel = Assert.IsType<Wpf.Ui.Controls.Button>(
                panel.FindName("InterruptedCancelButton"));

            Assert.Equal(
                nameof(ExecutionViewModel.ResumeCommand),
                BindingOperations.GetBinding(resume, ButtonBase.CommandProperty)?.Path.Path);
            Assert.Equal(
                nameof(ExecutionViewModel.CancelInterruptedCommand),
                BindingOperations.GetBinding(cancel, ButtonBase.CommandProperty)?.Path.Path);

            Assert.Equal(
                nameof(ExecutionViewModel.CanResumeInterrupted),
                BindingOperations.GetBinding(resume, UIElement.IsEnabledProperty)?.Path.Path);
            Assert.Equal(
                nameof(ExecutionViewModel.CanCancelInterrupted),
                BindingOperations.GetBinding(cancel, UIElement.IsEnabledProperty)?.Path.Path);

            Border alert = Assert.IsType<Border>(panel.FindName("InterruptedRunAlert"));

            Assert.Equal(
                nameof(ExecutionViewModel.HasInterruptedExecution),
                BindingOperations.GetBinding(alert, UIElement.VisibilityProperty)?.Path.Path);

            // Sin corrida interrumpida la tarjeta no se muestra: no es un adorno permanente.
            Assert.Equal(Visibility.Collapsed, alert.Visibility);
        });
    }
}
