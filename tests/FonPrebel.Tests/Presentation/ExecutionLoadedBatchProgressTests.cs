using System.Windows;
using System.Windows.Controls;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views.Shared;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// A92: con un lote cargado y nada corriendo, la pantalla muestra una sola verdad —la que quedó guardada—. Una
/// fase completada cuenta todos sus subprocesos, una pendiente ninguno y una cortada a la mitad ninguno, pero
/// con la nota honesta de que su detalle no se guardó. La barra general suma esos cierres sobre los 25.
/// </summary>
/// <remarks>
/// Las pruebas del anillo y de la tarjeta pasan por el refresco real de la pantalla: la derivación no se arma a
/// mano en el ítem, porque la decisión de qué fuente gana vive una sola vez en el ViewModel.
/// </remarks>
public sealed class ExecutionLoadedBatchProgressTests
{
    [Fact]
    public async Task A_loaded_batch_with_phases_one_and_two_completed_shows_ring_rows_and_general_at_the_persisted_truth()
    {
        using RunFixture fixture = new(stateQuery: new LoadedBatchQuery(CompletedBatch()));
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        RunProgress general = fixture.Execution.RunProgress;
        ExecutionPhaseItem phase1 = fixture.Execution.Phases[0];
        ExecutionPhaseItem phase2 = fixture.Execution.Phases[1];

        // Fase 1 completada: sus cinco partes cerradas y sus cinco filas al 100 %.
        Assert.Equal(5, phase1.Total);
        Assert.Equal(5, phase1.ClosedCount);
        Assert.Equal("100", phase1.PercentText);
        Assert.All(phase1.Steps, row =>
        {
            Assert.Equal(100, row.Percent);
            Assert.True(row.IsBarFull);
        });

        // Fase 2 completada: sus ocho partes cerradas y sus ocho filas al 100 %.
        Assert.Equal(8, phase2.Total);
        Assert.Equal(8, phase2.ClosedCount);
        Assert.Equal("100", phase2.PercentText);
        Assert.All(phase2.Steps, row => Assert.Equal(100, row.Percent));

        // La barra general suma los 13 subprocesos cerrados sobre los 25 de la corrida.
        Assert.Equal(13, general.ClosedCount);
        Assert.Equal(52, general.Percent);
        Assert.Equal("52", general.PercentText);
    }

    [Fact]
    public async Task A_loaded_batch_with_phase_three_pending_shows_zero_and_no_note()
    {
        using RunFixture fixture = new(stateQuery: new LoadedBatchQuery(CompletedBatch()));
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        ExecutionPhaseItem phase3 = fixture.Execution.Phases[2];

        Assert.Equal(5, phase3.Total);
        Assert.Equal(0, phase3.ClosedCount);
        Assert.Equal("0", phase3.PercentText);
        Assert.All(phase3.Steps, row => Assert.Equal(0, row.Percent));

        StaTest.Run(() => Assert.Equal(Visibility.Collapsed, NoteOf(phase3).Visibility));
    }

    [Fact]
    public async Task A_phase_left_in_progress_counts_none_and_its_card_says_the_detail_was_not_saved()
    {
        using RunFixture fixture = new(stateQuery: new LoadedBatchQuery(InterruptedBatch()));
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        ExecutionPhaseItem phase2 = fixture.Execution.Phases[1];

        // La fase se cortó a la mitad: no se sabe cuántos pasos alcanzó a cerrar, así que no cuenta ninguno.
        Assert.Equal(0, phase2.ClosedCount);
        Assert.Equal("0", phase2.PercentText);
        Assert.Equal(
            (int)Math.Round(phase2.ClosedCount * 100.0 / phase2.Total, MidpointRounding.AwayFromZero),
            phase2.Progress.Percent);
        Assert.All(phase2.Steps, row => Assert.Equal(0, row.Percent));

        // El aviso vive donde están las filas en 0 %: la tarjeta del detalle de esa fase.
        StaTest.Run(() =>
        {
            TextBlock note = NoteOf(phase2);

            Assert.Equal(Visibility.Visible, note.Visibility);
            Assert.Contains("a medias", note.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("0 %", note.Text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task The_note_of_an_interrupted_phase_does_not_leak_into_a_completed_or_a_pending_phase()
    {
        using RunFixture fixture = new(stateQuery: new LoadedBatchQuery(CompletedBatch()));
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        StaTest.Run(() =>
        {
            Assert.Equal(Visibility.Collapsed, NoteOf(fixture.Execution.Phases[0]).Visibility);
            Assert.Equal(Visibility.Collapsed, NoteOf(fixture.Execution.Phases[1]).Visibility);
            Assert.Equal(Visibility.Collapsed, NoteOf(fixture.Execution.Phases[2]).Visibility);
        });
    }

    [Fact]
    public async Task While_a_run_is_live_the_derived_numbers_are_off_and_the_live_numbers_win()
    {
        using RunFixture fixture = new(stateQuery: new LoadedBatchQuery(CompletedBatch()));
        fixture.Gate.Report(true);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(52, fixture.Execution.RunProgress.Percent);

        bool sawLiveNumbersWhileReading = false;
        fixture.Reader.WhileReading = () =>
        {
            if (fixture.Execution.IsRunning
                && fixture.Execution.RunProgress.Percent == 0
                && fixture.Execution.RunProgress.For(1).ClosedCount == 0)
            {
                sawLiveNumbersWhileReading = true;
            }
        };

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.True(sawLiveNumbersWhileReading, "mientras la corrida vive gana su avance, no el del lote cargado.");
        Assert.Equal(4, fixture.Execution.RunProgress.For(1).ClosedCount);
    }

    /// <summary>La tarjeta ya armada de una fase, para leer la nota que dice si su detalle se guardó o no.</summary>
    private static TextBlock NoteOf(ExecutionPhaseItem item)
    {
        PhaseStepsCard card = new() { DataContext = item };

        card.Measure(new Size(520, double.PositiveInfinity));
        card.Arrange(new Rect(0, 0, card.DesiredSize.Width, card.DesiredSize.Height));
        card.UpdateLayout();

        return Assert.IsType<TextBlock>(card.FindName("InterruptedDetailNote"));
    }

    private static BatchStateSnapshot CompletedBatch() =>
        BatchWith(
            Completed(1, 10),
            Completed(2, 120, 127),
            Pending(3),
            Pending(4),
            Pending(5));

    private static BatchStateSnapshot InterruptedBatch() =>
        BatchWith(
            Completed(1, 10),
            new PhaseSnapshot(2, PhaseStatus.EN_EJECUCION, ProcessedCount: 3, TotalCount: 127),
            Pending(3),
            Pending(4),
            Pending(5));

    private static PhaseSnapshot Completed(int phase, int processed, int? total = null) =>
        new(phase, PhaseStatus.COMPLETADA, processed, total ?? processed);

    private static PhaseSnapshot Pending(int phase) => new(phase, PhaseStatus.PENDIENTE, 0, null);

    private static BatchStateSnapshot BatchWith(params PhaseSnapshot[] phases)
    {
        DateTime started = new(2026, 11, 1, 13, 0, 0, DateTimeKind.Utc);

        return new BatchStateSnapshot(
            7,
            "2026-11-007",
            2026,
            11,
            BatchStatus.LISTO_PARA_REANUDAR,
            started,
            "analista",
            [new ExecutionSnapshot(11, 1, BatchStatus.LISTO_PARA_REANUDAR, started, null, null, null, phases)]);
    }

    /// <summary>Estado persistido con un lote activo y ninguna ejecución reanudable aparte.</summary>
    private sealed class LoadedBatchQuery(BatchStateSnapshot batch) : IBatchStateQuery
    {
        public Task<BatchStateSnapshot?> GetBatchAsync(int batchId, CancellationToken cancellationToken = default) =>
            Task.FromResult<BatchStateSnapshot?>(batch.BatchId == batchId ? batch : null);

        public Task<BatchStateSnapshot?> GetActiveBatchAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<BatchStateSnapshot?>(batch);

        public Task<IReadOnlyList<BatchSummary>> ListBatchesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BatchSummary>>([]);

        public Task<RecoverableExecution?> FindResumableAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<RecoverableExecution?>(null);

        public Task<PlanillaRestorePoint?> FindPlanillaRestoreAsync(
            int executionId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<PlanillaRestorePoint?>(null);
    }
}
