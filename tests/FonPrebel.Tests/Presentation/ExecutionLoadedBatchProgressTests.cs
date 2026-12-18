using System.Windows;
using System.Windows.Controls;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views.Shared;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S97 (corrección de S89/S91): al abrir o reintentar un lote cargado, las fases que quedaron COMPLETADA muestran
/// su anillo y contadores completos; la fase en ejecución o esperando confirmación conserva el aviso honesto de
/// que su detalle no se guardó, sin inventar progreso. Las pendientes quedan en 0.
/// </summary>
/// <remarks>
/// Las pruebas del anillo y de la tarjeta pasan por el refresco real de la pantalla: la derivación no se arma a
/// mano en el ítem, porque la decisión de qué fuente gana vive una sola vez en el ViewModel.
/// </remarks>
public sealed class ExecutionLoadedBatchProgressTests
{
    [Fact]
    public async Task A_loaded_batch_shows_the_completed_phases_full_and_the_pending_ones_at_zero()
    {
        using RunFixture fixture = new(stateQuery: new LoadedBatchQuery(CompletedBatch()));
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        RunProgress general = fixture.Execution.RunProgress;

        // S97(1): las fases 1 y 2 quedaron COMPLETADA en la base: sus anillos y contadores se muestran llenos.
        Assert.Equal(13, general.ClosedCount);
        Assert.Equal(52, general.Percent);
        Assert.Equal("52", general.PercentText);

        foreach (ExecutionPhaseItem completed in fixture.Execution.Phases.Take(2))
        {
            Assert.Equal(completed.Total, completed.ClosedCount);
            Assert.Equal("100", completed.PercentText);
            Assert.Equal(100, completed.Progress.Percent);
            Assert.All(completed.Steps, row =>
            {
                Assert.Equal(100, row.Percent);
                Assert.True(row.IsBarFull);
                Assert.Equal(PhaseStepState.Closed, row.State);
            });
        }

        Assert.Equal(5, fixture.Execution.Phases[0].ClosedCount);
        Assert.Equal(8, fixture.Execution.Phases[1].ClosedCount);

        // Las fases que quedaron PENDIENTE siguen en cero, sin inventar avance.
        Assert.All(fixture.Execution.Phases.Skip(2), phase =>
        {
            Assert.Equal(0, phase.ClosedCount);
            Assert.Equal("0", phase.PercentText);
            Assert.All(phase.Steps, row =>
            {
                Assert.Equal(0, row.Percent);
                Assert.False(row.IsBarFull);
            });
        });

        // El estado persistido del lote sigue a la vista.
        Assert.Equal("Completada", fixture.Execution.Phases[0].StatusLabel);
        Assert.Equal("Completada", fixture.Execution.Phases[1].StatusLabel);
    }

    [Fact]
    public async Task A_batch_that_reached_the_email_phase_shows_phases_one_to_three_full_and_phase_four_without_invented_progress()
    {
        using RunFixture fixture = new(stateQuery: new LoadedBatchQuery(BatchWith(
            Completed(1, 10),
            Completed(2, 120, 127),
            Completed(3, 61, 61),
            new PhaseSnapshot(4, PhaseStatus.EN_EJECUCION, ProcessedCount: 0, TotalCount: 61),
            Pending(5))));
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        RunProgress general = fixture.Execution.RunProgress;

        // S97(1): llegó hasta correos porque terminó las tres fases anteriores: los tres anillos se ven llenos.
        Assert.Equal(18, general.ClosedCount);
        Assert.Equal(72, general.Percent);
        Assert.Equal("72", general.PercentText);
        Assert.Equal(5, fixture.Execution.Phases[0].ClosedCount);
        Assert.Equal(8, fixture.Execution.Phases[1].ClosedCount);
        Assert.Equal(5, fixture.Execution.Phases[2].ClosedCount);
        Assert.All(fixture.Execution.Phases.Take(3), phase => Assert.Equal("100", phase.PercentText));

        // S97(2): la fase en ejecución conserva el aviso de detalle no guardado y no inventa progreso.
        ExecutionPhaseItem email = fixture.Execution.Phases[3];

        Assert.Equal(0, email.ClosedCount);
        Assert.Equal("0", email.PercentText);
        Assert.True(email.IsDetailUnavailable);
        Assert.Contains("a medias", email.StepDetailNote, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("En ejecución", email.StatusLabel);
        StaTest.Run(() => Assert.Equal(Visibility.Visible, NoteOf(email).Visibility));
    }

    [Fact]
    public async Task A_phase_waiting_for_confirmation_keeps_the_detail_unavailable_note_without_invented_progress()
    {
        using RunFixture fixture = new(stateQuery: new LoadedBatchQuery(BatchWith(
            Completed(1, 10),
            new PhaseSnapshot(2, PhaseStatus.ESPERANDO_CONFIRMACION, ProcessedCount: 0, TotalCount: 127),
            Completed(3, 5, 5),
            Pending(4),
            Pending(5))));
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        ExecutionPhaseItem waiting = fixture.Execution.Phases[1];

        Assert.Equal(0, waiting.ClosedCount);
        Assert.Equal("0", waiting.PercentText);
        Assert.True(waiting.IsDetailUnavailable);
        Assert.Equal("Esperando confirmación", waiting.StatusLabel);

        // S97(1): las fases COMPLETADA siguen llenas.
        Assert.Equal(5, fixture.Execution.Phases[0].ClosedCount);
        Assert.Equal(5, fixture.Execution.Phases[2].ClosedCount);
        StaTest.Run(() => Assert.Equal(Visibility.Visible, NoteOf(waiting).Visibility));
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
    public async Task While_a_run_is_live_the_live_numbers_win_and_at_the_end_the_progress_stays()
    {
        using RunFixture fixture = new(stateQuery: new LoadedBatchQuery(CompletedBatch()));
        fixture.Gate.Report(true);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        // S97: el lote cargado muestra llenas las fases que quedaron COMPLETADA.
        Assert.Equal(52, fixture.Execution.RunProgress.Percent);

        int reads = 0;
        bool sawLiveNumbersWhileReading = false;
        fixture.Reader.WhileReading = () =>
        {
            reads++;

            if (reads == 2
                && fixture.Execution.IsRunning
                && fixture.Execution.RunProgress.For(1).ClosedCount == 1)
            {
                sawLiveNumbersWhileReading = true;
            }
        };

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.True(sawLiveNumbersWhileReading, "mientras la corrida vive gana su avance, no el del lote cargado.");
        // S91: al terminar la corrida conserva el avance logrado en lugar de volver a cero.
        Assert.Equal(4, fixture.Execution.RunProgress.For(1).ClosedCount);
        Assert.Equal(6, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal(24, fixture.Execution.RunProgress.Percent);
    }

    /// <summary>
    /// S117(1): las fases corren en orden, así que una fase persistida como FALLIDA cuya fase siguiente ya se ejecutó
    /// se muestra llena en su anillo: la fase 4 corrida demuestra que la fase 3 hizo su trabajo. El estado visible
    /// acompaña al anillo lleno en lugar de decir «Fallida» junto a un 100 %.
    /// </summary>
    [Fact]
    public async Task S117_a_failed_phase_whose_next_phase_already_ran_shows_its_ring_full()
    {
        using RunFixture fixture = new(stateQuery: new LoadedBatchQuery(BatchWith(
            Completed(1, 10),
            Completed(2, 120, 127),
            new PhaseSnapshot(3, PhaseStatus.FALLIDA, ProcessedCount: 61, TotalCount: 61),
            Completed(4, 55, 61),
            Pending(5))));
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        ExecutionPhaseItem phase3 = fixture.Execution.Phases[2];

        Assert.Equal(5, phase3.Total);
        Assert.Equal(phase3.Total, phase3.ClosedCount);
        Assert.Equal(100, phase3.Progress.Percent);
        Assert.Equal("100", phase3.PercentText);
        Assert.False(phase3.IsDetailUnavailable);
        Assert.All(phase3.Steps, row => Assert.True(row.IsBarFull));

        // La barra general cuenta las partes cerradas de esa fase: 5 + 8 + 5 + 4 = 22 de 25.
        Assert.Equal(22, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal(88, fixture.Execution.RunProgress.Percent);

        // El estado visible es coherente con el anillo lleno.
        Assert.Equal("Completada con avisos", phase3.StatusLabel);

        // La fase pendiente que sigue no se llena por contagio.
        Assert.Equal(0, fixture.Execution.Phases[4].ClosedCount);
        Assert.Equal("Pendiente", fixture.Execution.Phases[4].StatusLabel);
    }

    /// <summary>
    /// S117(2): una fase fallida sin ninguna fase posterior ejecutada conserva su estado real: el anillo en cero y
    /// el rótulo que decide la base.
    /// </summary>
    [Fact]
    public async Task S117_a_failed_phase_without_a_later_phase_run_keeps_its_real_state_at_zero()
    {
        using RunFixture fixture = new(stateQuery: new LoadedBatchQuery(BatchWith(
            Completed(1, 10),
            Completed(2, 120, 127),
            new PhaseSnapshot(3, PhaseStatus.FALLIDA, ProcessedCount: 61, TotalCount: 61),
            Pending(4),
            Pending(5))));
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        ExecutionPhaseItem phase3 = fixture.Execution.Phases[2];

        Assert.Equal(0, phase3.ClosedCount);
        Assert.Equal(0, phase3.Progress.Percent);
        Assert.Equal("0", phase3.PercentText);
        Assert.All(phase3.Steps, row =>
        {
            Assert.Equal(0, row.Percent);
            Assert.False(row.IsBarFull);
        });
        Assert.Equal("Fallida", phase3.StatusLabel);

        // La barra general sigue midiendo sólo lo que la base dice que se terminó: 5 + 8 = 13 de 25.
        Assert.Equal(13, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal(52, fixture.Execution.RunProgress.Percent);
    }

    /// <summary>S130: al abrir, un lote LISTO no se carga solo: la aplicación arranca sin lote actual.</summary>
    [Fact]
    public async Task S130_a_listo_batch_is_not_loaded_at_startup()
    {
        using RunFixture fixture = new(stateQuery: new LoadedBatchQuery(BatchWith(BatchStatus.LISTO, Completed(1, 10))));
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.HasBatch);
        Assert.Empty(fixture.Execution.BatchCode);
    }

    /// <summary>S130: los lotes que necesitan atención sí se cargan al abrir, incluido LISTO_PARA_REANUDAR.</summary>
    [Theory]
    [InlineData(BatchStatus.EJECUTANDO)]
    [InlineData(BatchStatus.PAUSADO_POR_INCONSISTENCIA)]
    [InlineData(BatchStatus.VALIDANDO_RECUPERACION)]
    [InlineData(BatchStatus.LISTO_PARA_REANUDAR)]
    public async Task S130_a_batch_that_needs_attention_is_loaded_at_startup(BatchStatus status)
    {
        using RunFixture fixture = new(stateQuery: new LoadedBatchQuery(BatchWith(status, Completed(1, 10))));
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.HasBatch);
        Assert.Equal("2026-11-007", fixture.Execution.BatchCode);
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

    private static BatchStateSnapshot BatchWith(params PhaseSnapshot[] phases) =>
        BatchWith(BatchStatus.LISTO_PARA_REANUDAR, phases);

    private static BatchStateSnapshot BatchWith(BatchStatus status, params PhaseSnapshot[] phases)
    {
        DateTime started = new(2026, 11, 1, 13, 0, 0, DateTimeKind.Utc);

        return new BatchStateSnapshot(
            7,
            "2026-11-007",
            2026,
            11,
            status,
            started,
            "analista",
            [new ExecutionSnapshot(11, 1, status, started, null, null, null, phases)]);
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
