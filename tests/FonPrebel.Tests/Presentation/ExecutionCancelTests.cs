using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// T2 y §2.27: cancelar una corrida en curso. El botón pregunta primero en un modal; sin confirmación la
/// corrida sigue igual, y con confirmación se detiene entre pasos, cierra la fase en curso como cancelada y deja
/// el lote en <c>CANCELADO_POR_ANALISTA</c>, que se descarta: no se reanuda, no se reprocesa y no aparece como
/// trabajo pendiente.
/// </summary>
/// <remarks>
/// La corrida es la de verdad —libros y confirmación dobles, base SQLite real—, así que el estado que se afirma
/// se lee con un contexto nuevo desde la base, no desde una propiedad de la pantalla. El gancho de cada prueba
/// dispara el botón de cancelar en un punto concreto del flujo para probar que la cancelación se atiende entre
/// pasos y nunca dentro de la escritura del libro.
/// </remarks>
public sealed class ExecutionCancelTests
{
    /// <summary>
    /// §2.27 regla 6: si el analista cierra el modal sin confirmar, la corrida sigue y escribe. El botón de
    /// cancelar estaba habilitado porque la corrida estaba viva, y el modal se mostró una sola vez.
    /// </summary>
    [Fact]
    public async Task Closing_the_modal_without_confirming_leaves_the_run_running()
    {
        using CancelRunFixture fixture = new();

        fixture.Dialog.CancelResponse = false;

        bool canCancelWhileAsking = false;
        string cancelTitle = string.Empty;

        fixture.Dialog.WhileConfirmingWrite = () =>
        {
            canCancelWhileAsking = fixture.Execution.CanCancel;
            fixture.Execution.CancelCommand.Execute(null);
            cancelTitle = fixture.Dialog.LastCancelTitle;
        };

        await fixture.RunAsync();

        Assert.True(canCancelWhileAsking, "con la corrida en curso CANCELAR tiene que estar habilitado.");
        Assert.Equal(1, fixture.Dialog.CancelRequests);
        Assert.Equal(ExecutionNotices.CancelConfirmationTitle, cancelTitle);

        // §2.27: el botón dice «Cancelar y deshacer» y en ningún texto de la acción se usa «abortar».
        Assert.Equal("Cancelar y deshacer", fixture.Execution.CancelActionText);
        Assert.DoesNotContain("abort", fixture.Execution.CancelActionText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("abort", fixture.Execution.CancelToolTip, StringComparison.OrdinalIgnoreCase);

        // La corrida siguió hasta la escritura y la fase 2 terminó como completada.
        Assert.Equal(1, fixture.Writer.ApplyCalls);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.CompletePhase.StateLabel);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();
        PhaseExecution completing = await context.PhaseExecutions
            .SingleAsync(phase => phase.BatchExecutionId == execution.Id && phase.Phase == 2);

        Assert.NotEqual(BatchStatus.CANCELADO_POR_ANALISTA, batch.Status);
        Assert.NotEqual(BatchStatus.CANCELADO_POR_ANALISTA, execution.Status);
        Assert.Equal(PhaseStatus.COMPLETADA, completing.Status);
    }

    /// <summary>
    /// §2.27 reglas 2 y 4: con la confirmación, la corrida se detiene antes de escribir, la fase en curso queda
    /// cancelada con su motivo y el lote queda en <c>CANCELADO_POR_ANALISTA</c> en las dos tablas.
    /// </summary>
    [Fact]
    public async Task Confirming_the_cancel_before_the_write_discards_the_batch_as_cancelled_by_the_analyst()
    {
        using CancelRunFixture fixture = new();

        bool cancelButtonWhileStopPending = false;

        fixture.Dialog.CancelResponse = true;
        fixture.Dialog.WhileConfirmingWrite = () =>
        {
            fixture.Execution.CancelCommand.Execute(null);
            cancelButtonWhileStopPending = fixture.Execution.ShowsCancelAction;
        };

        await fixture.RunAsync();

        // La escritura no llegó a empezar: la cancelación se atendió en el punto de control anterior.
        Assert.Equal(0, fixture.Writer.ApplyCalls);
        Assert.Equal(1, fixture.Dialog.CancelRequests);
        Assert.False(fixture.Execution.IsRunning);
        Assert.Equal(RunPhaseItem.CancelledState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Equal("Cancelado por el analista", fixture.Execution.BatchStatusText);
        Assert.Contains("cancelado por el analista", fixture.Execution.RunResultText, StringComparison.Ordinal);

        // §2.27 regla 7 con la corrección del verificador (B5): pedir la parada deshabilita el botón, pero no lo
        // esconde hasta que la corrida de verdad se detiene; ya atendida, el botón desaparece y el play vuelve.
        Assert.True(
            cancelButtonWhileStopPending,
            "mientras la parada no se atienda el botón sigue visible, aunque ya no se pueda pulsar.");
        Assert.False(fixture.Execution.ShowsCancelAction);
        Assert.True(fixture.Execution.CanStart);
        Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, fixture.Execution.ActionState);

        // §2.27 regla 1: el modal dice lo que de verdad pasa, en lenguaje llano y sin la palabra «abortar».
        Assert.Equal(ExecutionNotices.CancelConfirmationTitle, fixture.Dialog.LastCancelTitle);
        Assert.Contains("vuelve a como estaba", fixture.Dialog.LastCancelMessage, StringComparison.Ordinal);
        Assert.Contains("carpeta de descartados", fixture.Dialog.LastCancelMessage, StringComparison.Ordinal);
        Assert.Contains(
            "no se tendrán en cuenta para el envío de correos",
            fixture.Dialog.LastCancelMessage,
            StringComparison.Ordinal);
        Assert.Contains("se descarta", fixture.Dialog.LastCancelMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("abort", fixture.Dialog.LastCancelMessage, StringComparison.OrdinalIgnoreCase);

        // §2.27 regla 8: la aplicación no borra archivos; la PLANILLA sigue en su carpeta, intacta.
        Assert.True(File.Exists(fixture.PlanillaPath));
        Assert.Equal(CancelRunFixture.PlanillaBytes, await File.ReadAllBytesAsync(fixture.PlanillaPath));

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();

        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, batch.Status);
        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, execution.Status);
        Assert.NotNull(execution.FinishedAtUtc);

        List<PhaseExecution> phases = await context.PhaseExecutions
            .Where(phase => phase.BatchExecutionId == execution.Id)
            .OrderBy(phase => phase.Phase)
            .ToListAsync();

        PhaseExecution reading = phases.Single(phase => phase.Phase == 1);
        PhaseExecution completing = phases.Single(phase => phase.Phase == 2);

        Assert.Equal(PhaseStatus.COMPLETADA, reading.Status);

        Assert.Equal(PhaseStatus.CANCELADA, completing.Status);
        Assert.Equal("CANCELADO_POR_ANALISTA", completing.LastErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(completing.LastErrorMessage));
        Assert.NotNull(completing.FinishedAtUtc);

        // Las fases que no llegaron a correr no dicen que salieron bien.
        Assert.All(
            phases.Where(phase => phase.Phase > 2),
            phase => Assert.Equal(PhaseStatus.PENDIENTE, phase.Status));
    }

    /// <summary>
    /// §2.27 regla 5: la cancelación pedida mientras se escribe el libro se atiende al terminar el paso, nunca
    /// dentro. El archivo se termina de escribir y recién después la corrida se detiene con el lote descartado.
    /// </summary>
    [Fact]
    public async Task Cancelling_during_the_write_waits_for_the_step_and_never_interrupts_the_workbook()
    {
        using CancelRunFixture fixture = new();

        fixture.Dialog.CancelResponse = true;
        fixture.Writer.WhileWriting = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        // La escritura se hizo una vez y completa: no se interrumpió el reemplazo a medio camino.
        Assert.Equal(1, fixture.Writer.ApplyCalls);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();

        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, batch.Status);
        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, execution.Status);

        PhaseExecution completing = await context.PhaseExecutions
            .SingleAsync(phase => phase.BatchExecutionId == execution.Id && phase.Phase == 2);

        Assert.Equal(PhaseStatus.CANCELADA, completing.Status);
        Assert.Equal("CANCELADO_POR_ANALISTA", completing.LastErrorCode);
    }

    /// <summary>
    /// §2.27 regla 3: el lote cancelado por el analista se descarta. No se ofrece para reanudar, no es el lote
    /// activo y la pantalla, al volver a leer el estado como en un arranque, no muestra trabajo pendiente.
    /// </summary>
    [Fact]
    public async Task A_batch_cancelled_by_the_analyst_is_not_offered_for_resume_nor_as_pending_work()
    {
        using CancelRunFixture fixture = new();

        fixture.Dialog.CancelResponse = true;
        fixture.Dialog.WhileConfirmingWrite = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        int batchId;

        using (AppDbContext context = fixture.Context())
        {
            batchId = (await context.Batches.SingleAsync()).Id;
        }

        Assert.Null(await fixture.State.FindResumableAsync());
        Assert.Null(await fixture.State.GetActiveBatchAsync());

        BatchOperationResult<ExecutionAppended> resumed = await fixture.Batches.ResumeAsync(batchId);

        Assert.False(resumed.Succeeded);
        Assert.Equal(BatchOutcome.InvalidExecutionState, resumed.Outcome);
        Assert.Contains("CANCELADO_POR_ANALISTA", resumed.Detail!, StringComparison.Ordinal);

        // Ninguna ejecución nueva se creó al intentar reanudar.
        using AppDbContext after = fixture.Context();
        Assert.Single(await after.BatchExecutions.ToListAsync());

        // El arranque lee el mismo estado: el lote descartado no aparece como lote activo.
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.HasBatch);
        Assert.False(fixture.Execution.IsResumeAvailable);
        Assert.False(fixture.Execution.IsBatchRunning);
    }

    /// <summary>
    /// §2.27 regla 7: después de cancelar, la pantalla queda disponible y una corrida nueva abre su propio lote
    /// sin tocar el que se descartó.
    /// </summary>
    [Fact]
    public async Task The_screen_accepts_a_new_run_after_cancelling()
    {
        using CancelRunFixture fixture = new();

        fixture.Dialog.CancelResponse = true;
        fixture.Dialog.WhileConfirmingWrite = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        Assert.True(fixture.Execution.CanStart, "con la corrida cancelada tiene que poder iniciarse otra.");
        Assert.True(fixture.Execution.StartCommand.CanExecute(null));

        fixture.Dialog.WhileConfirmingWrite = null;
        fixture.Dialog.CancelResponse = false;

        await fixture.RunAsync();

        Assert.False(fixture.Execution.IsRunning);
        Assert.Equal(1, fixture.Writer.ApplyCalls);

        using AppDbContext context = fixture.Context();
        List<Batch> batches = await context.Batches.OrderBy(batch => batch.Id).ToListAsync();

        Assert.Equal(2, batches.Count);

        // El primero sigue descartado y no se tocó; el segundo es la corrida nueva.
        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, batches[0].Status);
        Assert.NotEqual(BatchStatus.CANCELADO_POR_ANALISTA, batches[1].Status);
        Assert.NotEqual(batches[0].Code, batches[1].Code);
    }
}
