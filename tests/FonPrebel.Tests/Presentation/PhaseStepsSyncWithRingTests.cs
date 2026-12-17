using System.IO;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// §2.25 (spec 0.27): la tarjeta del detalle va sincronizada con el anillo. Las dos leen el mismo avance del
/// mismo <see cref="FonPrebel.Presentation.ViewModels.Execution.PhaseProgress"/>, así que el anillo no puede ir por
/// 6 de 10 partes mientras la tarjeta muestra las filas vacías: la fila del subproceso en curso se ve en curso y
/// nombra cuál es, y el subproceso sigue siendo atómico.
/// </summary>
/// <remarks>
/// La prueba mira mientras la fase está trabajando de verdad, dentro del paso que la aplicación está haciendo: el
/// lector del libro avisa en mitad de la lectura de la PLANILLA y el escritor en mitad de la escritura. No se
/// simula el avance a mano: se lee lo que la pantalla expone en ese instante.
/// </remarks>
public sealed class PhaseStepsSyncWithRingTests
{
    private static readonly IReadOnlyList<PhaseSubprocessInfo> Phase1 = SubprocessCatalog.ForPhase(1);

    private static readonly IReadOnlyList<PhaseSubprocessInfo> Phase2 = SubprocessCatalog.ForPhase(2);

    [Fact]
    public async Task While_the_phase_reads_the_planilla_the_card_shows_the_closed_step_and_the_one_in_course()
    {
        using RunFixture fixture = new(stateQuery: new NoBatchQuery());
        fixture.Gate.Report(true);

        // Lo leído se guarda en el gancho y se afirma al final, fuera de él: una aserción que falle ahí adentro la
        // absorbe el manejo de errores de la propia fase y la prueba pasaría sin haber mirado nada.
        ExecutionPhaseCard? seen = null;

        // La lectura de la BASE ya cerró su subproceso; la de la PLANILLA es la que se está haciendo.
        fixture.Reader.WhileReading = () =>
        {
            if (fixture.Reader.RequestedSheets.Count == 2)
            {
                seen = CardOf(fixture, phase: 1);
            }
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(2, fixture.Reader.ReadCalls);

        ExecutionPhaseCard reading = seen ?? throw new InvalidOperationException(
            "La prueba no alcanzó a leer la tarjeta mientras la fase leía la planilla.");

        // El anillo y la tarjeta dicen lo mismo en el mismo instante: 1 de 5 partes.
        Assert.Equal(1, reading.RingClosed);
        Assert.Equal(Phase1.Count, reading.Total);

        // Una fila llena por subproceso cerrado, la siguiente en curso y el resto pendiente.
        Assert.Equal(1, reading.ClosedRows);
        Assert.Equal(1, reading.InProgressRows);
        Assert.Equal(Phase1.Count - 2, reading.PendingRows);

        // La fila en curso nombra el subproceso que la aplicación está haciendo: leer la PLANILLA.
        Assert.Equal(Phase1[1].Name, reading.InProgressName);
    }

    [Fact]
    public async Task While_the_phase_writes_the_card_shows_one_full_row_per_closed_subprocess_and_the_writer_in_course()
    {
        using RunFixture fixture = new(stateQuery: new NoBatchQuery());
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            []);

        ExecutionPhaseCard? seen = null;

        fixture.Writer.WhileWriting = () => seen = CardOf(fixture, phase: 2);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.Equal(1, fixture.Writer.ApplyCalls);

        ExecutionPhaseCard writing = seen ?? throw new InvalidOperationException(
            "La prueba no alcanzó a leer la tarjeta mientras la fase escribía.");

        // Tres subprocesos cerrados de ocho: el índice, las incongruencias y la confirmación.
        Assert.Equal(3, writing.RingClosed);
        Assert.Equal(Phase2.Count, writing.Total);
        Assert.Equal(3, writing.ClosedRows);
        Assert.Equal(1, writing.InProgressRows);

        // El que la aplicación está haciendo es el respaldo del libro: la escritura lo hace en ese orden.
        Assert.Equal(Phase2[3].Name, writing.InProgressName);
        Assert.Equal("37,5", writing.RingPercentText);
    }

    [Fact]
    public async Task The_ring_count_and_the_closed_rows_of_the_card_come_from_the_same_progress()
    {
        using RunFixture fixture = new(stateQuery: new NoBatchQuery());
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            []);

        List<(int Ring, int Rows)> samples = [];

        fixture.Writer.WhileWriting = () =>
        {
            ExecutionPhaseCard writing = CardOf(fixture, phase: 2);

            samples.Add((writing.RingClosed, writing.ClosedRows));
        };

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        // Se leyó de verdad mientras la fase trabajaba, y no hay ninguna muestra en la que discrepen.
        Assert.Single(samples);
        Assert.All(samples, sample => Assert.Equal(sample.Ring, sample.Rows));

        // Al terminar, la fase 2 queda con sus siete subprocesos cerrados: el anillo y la tarjeta siguen iguales.
        ExecutionPhaseCard finished = CardOf(fixture, phase: 2);

        Assert.Equal(finished.RingClosed, finished.ClosedRows);
        Assert.Equal(0, finished.InProgressRows);
    }

    [Fact]
    public async Task A_finished_phase_still_shows_every_row_closed()
    {
        using RunFixture fixture = new(stateQuery: new NoBatchQuery());
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = new PlanillaFillPlan(
            [new PlanillaFillValue(3, "CUOTA MENSUAL", "10")],
            [],
            [],
            [],
            [],
            []);

        // Se observa mientras la fase 2 escribe: la fase 1 ya terminó y su anillo y su tarjeta siguen iguales.
        ExecutionPhaseCard? finishedReading = null;
        fixture.Writer.WhileWriting = () => finishedReading = CardOf(fixture, phase: 1);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.NotNull(finishedReading);
        Assert.Equal(4, finishedReading!.RingClosed);
        Assert.Equal(4, finishedReading.ClosedRows);
        Assert.Equal(0, finishedReading.InProgressRows);
        Assert.Equal(80, finishedReading.RingPercent);

        // S91: la fase 2 terminada conserva sus filas cerradas, y la fase que no se ejecutó sigue en cero.
        ExecutionPhaseCard finishedCompleting = CardOf(fixture, phase: 2);

        Assert.Equal(7, finishedCompleting.RingClosed);
        Assert.Equal(7, finishedCompleting.ClosedRows);
        Assert.Equal(0, finishedCompleting.InProgressRows);

        ExecutionPhaseCard notRun = CardOf(fixture, phase: 4);

        Assert.Equal(0, notRun.RingClosed);
        Assert.Equal(0, notRun.ClosedRows);
        Assert.Equal(0, notRun.InProgressRows);
    }

    [Fact]
    public void A_phase_that_closes_everything_at_once_lists_every_row_full_without_waiting()
    {
        // Regla 4: una fase de milisegundos se llena de golpe. Cerrar no programa nada ni espera un reloj: cuando
        // MarkClosed vuelve, la fila ya está llena y no queda ningún paso en curso.
        PhaseProgress progress = new(5);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(5, snapshot: null, progress);

        foreach (PhaseSubprocessInfo step in SubprocessCatalog.ForPhase(5))
        {
            progress.MarkClosed(step.Id);
        }

        progress.MarkFinished();

        Assert.All(item.Steps, row => Assert.Equal(PhaseStepState.Closed, row.State));
        Assert.All(item.Steps, row => Assert.True(row.IsBarFull));
        Assert.Equal(100, progress.Percent);
    }

    [Fact]
    public void The_card_only_marks_a_row_in_course_while_the_phase_is_working()
    {
        // Regla 2: «en curso» lo dice la fase, no la pantalla. Sin lote y sin nadie trabajando, el primero de la
        // lista es todavía el pendiente de siempre y no se pinta como «en curso»; con la fase en ejecución, ese
        // mismo paso sí se ve en curso.
        ExecutionPhaseItem idle = ExecutionPhaseItem.WithoutBatch(2);

        Assert.All(idle.Steps, row => Assert.NotEqual(PhaseStepState.InProgress, row.State));
        Assert.Equal(string.Empty, idle.RunningStepNote);

        ExecutionPhaseItem working = ExecutionPhaseItem.ForPhase(
            2,
            new PhaseSnapshot(2, PhaseStatus.EN_EJECUCION, ProcessedCount: 0, TotalCount: 8),
            new PhaseProgress(2));

        Assert.Single(working.Steps, row => row.State == PhaseStepState.InProgress);
        Assert.Equal(Phase2[0].Name, working.Steps[0].Name);
    }

    [Fact]
    public void The_card_names_the_subprocess_in_course_next_to_the_percentage()
    {
        // Regla 2: la fila en curso dice cuál es, y la tarjeta lo repite al frente para que el analista no tenga
        // que desplazarse hasta la fila cuando la fase tiene ocho pasos.
        string card = File.ReadAllText(Path.Combine(Root(), "src/Fonprebel/Presentation/Views/Shared/PhaseStepsCard.xaml"));

        Assert.Contains("RunningStepNote", card, StringComparison.Ordinal);
    }

    [Fact]
    public void While_the_phase_works_the_card_says_which_subprocess_is_in_course()
    {
        PhaseProgress progress = new(2);
        ExecutionPhaseItem item = ExecutionPhaseItem.ForPhase(
            2,
            new PhaseSnapshot(2, PhaseStatus.EN_EJECUCION, ProcessedCount: 0, TotalCount: 8),
            progress);

        // Sin nada cerrado, el primero es el que la fase está haciendo y la tarjeta lo nombra.
        Assert.Equal(ExecutionLabels.RunningStep(Phase2[0].Name), item.RunningStepNote);

        progress.MarkClosed(Phase2[0].Id);
        progress.MarkClosed(Phase2[1].Id);

        Assert.Equal(ExecutionLabels.RunningStep(Phase2[2].Name), item.RunningStepNote);

        // Terminada la fase no queda ningún paso en curso y el aviso no nombra a nadie: no se inventa un «actual».
        foreach (PhaseSubprocessInfo step in Phase2.Skip(2))
        {
            progress.MarkClosed(step.Id);
        }

        progress.MarkFinished();

        Assert.Equal(string.Empty, item.RunningStepNote);
    }

    /// <summary>Lo que la pantalla expone de una fase en este instante, contado por el estado de sus filas.</summary>
    private static ExecutionPhaseItem PhaseItemOf(RunFixture fixture, int phase) =>
        fixture.Execution.Phases.Single(candidate => candidate.Number == phase);

    private static ExecutionPhaseCard CardOf(RunFixture fixture, int phase) => CardOf(PhaseItemOf(fixture, phase));

    private static ExecutionPhaseCard CardOf(ExecutionPhaseItem item)
    {
        return new ExecutionPhaseCard(
            RingClosed: item.ClosedCount,
            RingPercent: item.Progress.Percent,
            RingPercentText: item.PercentText,
            Total: item.Total,
            Rows: item.Steps.Count,
            ClosedRows: item.Steps.Count(row => row.State == PhaseStepState.Closed),
            InProgressRows: item.Steps.Count(row => row.State == PhaseStepState.InProgress),
            PendingRows: item.Steps.Count(row => row.State == PhaseStepState.Pending),
            InProgressName: item.Steps.FirstOrDefault(row => row.State == PhaseStepState.InProgress)?.Name);
    }

    /// <summary>La raíz del repositorio: las pruebas de vista leen el XAML como texto, sin hilo de interfaz.</summary>
    private static string Root()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FonPrebel.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }

    /// <summary>La lectura de una fase, ya contada, sin que la prueba repita el conteo en cada aserción.</summary>
    private sealed record ExecutionPhaseCard(        int RingClosed,
        int RingPercent,
        string RingPercentText,
        int Total,
        int Rows,
        int ClosedRows,
        int InProgressRows,
        int PendingRows,
        string? InProgressName);

    /// <summary>Estado persistido sin lote: la corrida empieza de cero y no hay nada que reanudar.</summary>
    private sealed class NoBatchQuery : FonPrebel.Application.Interfaces.IBatchStateQuery
    {
        public Task<FonPrebel.Application.Interfaces.BatchStateSnapshot?> GetBatchAsync(
            int batchId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<FonPrebel.Application.Interfaces.BatchStateSnapshot?>(null);

        public Task<FonPrebel.Application.Interfaces.BatchStateSnapshot?> GetActiveBatchAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<FonPrebel.Application.Interfaces.BatchStateSnapshot?>(null);

        public Task<IReadOnlyList<FonPrebel.Application.Interfaces.BatchSummary>> ListBatchesAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FonPrebel.Application.Interfaces.BatchSummary>>([]);

        public Task<FonPrebel.Application.Interfaces.RecoverableExecution?> FindResumableAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<FonPrebel.Application.Interfaces.RecoverableExecution?>(null);

        public Task<FonPrebel.Application.Interfaces.PlanillaRestorePoint?> FindPlanillaRestoreAsync(
            int executionId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<FonPrebel.Application.Interfaces.PlanillaRestorePoint?>(null);
    }
}
