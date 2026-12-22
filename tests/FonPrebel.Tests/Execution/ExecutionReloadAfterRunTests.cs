using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Configuration;
using FonPrebel.Tests.Execution;
using FonPrebel.Tests.Logging;
using FonPrebel.Tests.Presentation;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// S155 (spec 0.55): al terminar una corrida la pantalla de Ejecución vuelve a leer el estado persistido —cabecera,
/// estado, hora de actualización y banderas del play—; el tablero conserva el avance logrado (S161, spec 0.58),
/// y una corrida interrumpida no deja crear un lote nuevo pulsando el play.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionReloadAfterRunTests
{
    /// <summary>
    /// Al terminar una corrida fallida la pantalla relee el estado: la hora de actualización cambia, el lote
    /// persistido queda en la cabecera, la corrida que quedó «en ejecución» se ofrece como interrumpida con sus dos
    /// salidas, el play queda deshabilitado y los anillos reflejan la foto persistida (la fase 2 fallida en 0, no
    /// congelada a medias). Pulsar el play no crea un lote nuevo.
    /// </summary>
    [Fact]
    public async Task S155_after_a_failed_run_the_screen_rereads_the_state_and_pressing_play_creates_no_new_batch()
    {
        using S155ReloadFixture fixture = new();
        fixture.Writer.Failure = new WorkbookWriteException(
            "La verificación posterior no coincidió con lo que se escribió.");

        await fixture.RunAsync();

        (_, _, string persistedCode) = await fixture.SingleExecutionAsync();

        Assert.False(fixture.Execution.IsRunning);
        Assert.StartsWith("Actualizado a las ", fixture.Execution.LastRefreshText, StringComparison.Ordinal);
        Assert.Equal(persistedCode, fixture.Execution.BatchCode);
        Assert.True(fixture.Execution.HasBatch);

        // La corrida quedó «en ejecución» sin proceso vivo: la pantalla la reconoce y ofrece las dos salidas.
        Assert.True(fixture.Execution.HasInterruptedExecution);
        Assert.True(fixture.Execution.ShowsInterruptedActions);
        Assert.Contains(persistedCode, fixture.Execution.InterruptedExecutionText, StringComparison.Ordinal);
        Assert.False(fixture.Execution.IsBatchRunning);

        // El play queda deshabilitado, por el botón y por la acción.
        Assert.False(fixture.Execution.CanStart);
        Assert.False(fixture.Execution.StartCommand.CanExecute(null));
        Assert.False(fixture.Execution.PrimaryActionIsEnabled);

        // S161: el tablero conserva el avance logrado: la fase 1 completa y la 2 con lo que alcanzó antes de
        // fallar, marcada «Fallida» y no congelada a medias.
        Assert.Equal(5, fixture.Execution.RunProgress.For(1).ClosedCount);
        Assert.Equal(3, fixture.Execution.RunProgress.For(2).ClosedCount);
        Assert.Equal(8, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal("Completada", fixture.Execution.Phases[0].StatusLabel);
        Assert.Equal("Fallida", fixture.Execution.Phases[1].StatusLabel);

        // Pulsar el play —el botón o la acción— no crea un lote nuevo.
        int readsBefore = fixture.Reader.ReadCalls;

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);
        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(1, await fixture.CountBatchesAsync());
        Assert.Equal(readsBefore, fixture.Reader.ReadCalls);
    }

    /// <summary>
    /// Con el lote cancelado desde el Historial, al volver a Ejecución la pantalla queda sin lote y con los cinco
    /// anillos en cero: no sobrevive el 25 % «Fallida» de la corrida anterior.
    /// </summary>
    [Fact]
    public async Task S155_a_batch_cancelled_from_history_leaves_the_screen_without_batch_and_rings_at_zero()
    {
        using S155ReloadFixture fixture = new();

        await fixture.RunAsync();

        (int batchId, int executionId, string code) = await fixture.SingleExecutionAsync();

        Assert.True(fixture.Execution.HasBatch);
        Assert.Equal(code, fixture.Execution.BatchCode);
        Assert.True(fixture.Execution.RunProgress.ClosedCount > 0, "la corrida debía mostrar avance logrado.");

        // El analista cancela el lote desde «Historial y reportes» y vuelve a Ejecución: la vista llama a Activate,
        // que vuelve a leer el estado con RefreshCommand.
        await fixture.CloseExecutionAsCancelledAsync(executionId);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.HasBatch);
        Assert.True(fixture.Execution.ShowsEmptyState);
        Assert.Equal(string.Empty, fixture.Execution.BatchCode);
        Assert.False(fixture.Execution.IsBatchRunning);
        Assert.False(fixture.Execution.HasInterruptedExecution);

        // S161: el tablero conserva el avance de la corrida aunque el lote ya no esté activo; no vuelve a cero solo.
        Assert.Equal(18, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal(72, fixture.Execution.RunProgress.Percent);
        Assert.Equal("72", fixture.Execution.RunProgress.PercentText);

        foreach (ExecutionPhaseItem phase in fixture.Execution.Phases.Take(3))
        {
            Assert.Equal(phase.Total, phase.ClosedCount);
            Assert.Equal(phase.Total, phase.Progress.ClosedCount);
        }

        foreach (ExecutionPhaseItem phase in fixture.Execution.Phases.Skip(3))
        {
            Assert.Equal(0, phase.ClosedCount);
            Assert.Equal(0, phase.Progress.ClosedCount);
        }

        // Y el lote sigue cancelado en la base: la lectura no lo tocó.
        BatchStateSnapshot? active = await fixture.State.GetActiveBatchAsync();

        Assert.Null(active);
    }

    /// <summary>
    /// Una ejecución que quedó «en ejecución» sin proceso vivo muestra el aviso de corrida interrumpida con sus dos
    /// salidas, deja el play deshabilitado y pulsarlo no crea un lote nuevo.
    /// </summary>
    [Fact]
    public async Task S155_an_interrupted_execution_offers_its_two_exits_and_play_cannot_create_a_new_batch()
    {
        using S155ReloadFixture fixture = new();
        fixture.Gate.Report(true);

        BatchOperationResult<BatchCreated> created = await fixture.Batches.CreateAsync(
            new BatchCreationRequest(2026, 11, "analista"));

        Assert.True(created.Succeeded, $"El lote de prueba debe crearse: {created.Outcome} {created.Detail}");

        BatchOperationResult<ExecutionAppended> started = await fixture.Batches
            .StartExecutionAsync(created.Value!.ExecutionId);

        Assert.True(started.Succeeded, $"La ejecución debe quedar abierta: {started.Outcome} {started.Detail}");

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.HasInterruptedExecution);
        Assert.Equal(created.Value.Code, fixture.Execution.BatchCode);
        Assert.Contains(created.Value.Code, fixture.Execution.InterruptedExecutionText, StringComparison.Ordinal);
        Assert.True(fixture.Execution.ShowsInterruptedActions);
        Assert.True(fixture.Execution.CanResumeInterrupted);
        Assert.True(fixture.Execution.CanCancelInterrupted);
        Assert.False(fixture.Execution.CanStart);
        Assert.False(fixture.Execution.StartCommand.CanExecute(null));
        Assert.False(fixture.Execution.PrimaryActionIsEnabled);

        int readsBefore = fixture.Reader.ReadCalls;

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);
        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(1, await fixture.CountBatchesAsync());
        Assert.Equal(readsBefore, fixture.Reader.ReadCalls);
    }
}
