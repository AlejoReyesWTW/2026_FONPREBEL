using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Application.Services;

/// <summary>
/// T3 y Anexo F.7: la corrida que quedó en <c>EJECUTANDO</c> sin ningún proceso vivo. Un lote así deja la
/// pantalla bloqueada —el play no vuelve— y hasta hoy sólo se destrababa con SQL a mano.
/// </summary>
/// <remarks>
/// <para>
/// La detección es una regla sobre el estado ya leído más el registro de corridas vivas de la sesión
/// (<see cref="ILiveRunRegistry"/>), sin consultar la base otra vez y sin escribir nada. La cancelación cierra la
/// fase donde la corrida se detuvo y deja el lote descartado en
/// <see cref="BatchStatus.CANCELADO_POR_ANALISTA"/>, que es el estado que el código ya usa para un lote
/// cancelado por el analista (§2.27): no se reanuda, no se reprocesa y no se le envían correos.
/// </para>
/// <para>
/// No reanuda: la salida de reanudar es la validación de huellas de <see cref="IBatchResumeService"/>, que deja el
/// lote <see cref="BatchStatus.LISTO_PARA_REANUDAR"/> y conserva lo que la corrida alcanzó a completar
/// (Anexo F.6, F.7 y F.9).
/// </para>
/// </remarks>
public sealed class InterruptedExecutionService : IInterruptedExecutionService
{
    /// <summary>Código con el que queda cerrada la fase donde la corrida se detuvo (§2.27 regla 4).</summary>
    public const string CancelErrorCode = nameof(BatchStatus.CANCELADO_POR_ANALISTA);

    /// <summary>Motivo cuando la corrida se detuvo dentro de una fase: la fase queda cerrada sin terminar.</summary>
    public const string CancelReasonRunning =
        "El analista canceló la corrida interrumpida: el proceso que la hacía ya no estaba, la fase quedó cerrada " +
        "sin terminar y el lote se descarta.";

    /// <summary>Motivo cuando la corrida se detuvo antes de empezar la fase siguiente.</summary>
    public const string CancelReasonNotStarted =
        "El analista canceló la corrida interrumpida: el proceso que la hacía ya no estaba, la fase no llegó a " +
        "empezar y el lote se descarta.";

    private readonly IBatchService _batches;
    private readonly IPhaseExecutionService _phases;
    private readonly ILiveRunRegistry _liveRuns;
    private readonly ILogger<InterruptedExecutionService> _logger;

    public InterruptedExecutionService(
        IBatchService batches,
        IPhaseExecutionService phases,
        ILiveRunRegistry liveRuns,
        ILogger<InterruptedExecutionService> logger)
    {
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(phases);
        ArgumentNullException.ThrowIfNull(liveRuns);
        ArgumentNullException.ThrowIfNull(logger);

        _batches = batches;
        _phases = phases;
        _liveRuns = liveRuns;
        _logger = logger;
    }

    /// <inheritdoc />
    public InterruptedExecution? Detect(BatchStateSnapshot? activeBatch)
    {
        if (activeBatch is null || BatchStatusRules.IsTerminal(activeBatch.Status))
        {
            return null;
        }

        if (activeBatch.LastExecution is not { Status: BatchStatus.EJECUTANDO } execution)
        {
            return null;
        }

        if (_liveRuns.IsRunning(execution.ExecutionId))
        {
            return null;
        }

        InterruptedExecution interrupted = Describe(activeBatch, execution);

        _logger.LogWarning(
            "Lote {Codigo}: la ejecución {Ejecucion} quedó en EJECUTANDO y ningún proceso la está ejecutando. " +
            "Se detuvo en la fase {Fase} con {Completadas} fase(s) completada(s): el analista puede reanudar " +
            "validando las huellas o cancelar el lote (Anexo F.7 y F.10)",
            interrupted.BatchCode,
            interrupted.ExecutionId,
            interrupted.PhaseToClose?.ToString() ?? "desconocida",
            interrupted.CompletedPhases);

        return interrupted;
    }

    /// <inheritdoc />
    public async Task<BatchOperationResult> CancelAsync(
        InterruptedExecution interrupted,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(interrupted);

        BatchOperationResult phase = interrupted.PhaseToClose is int phaseNumber
            ? await ClosePhaseAsync(interrupted, phaseNumber, cancellationToken).ConfigureAwait(false)
            : BatchOperationResult.Success;

        // El lote se cierra aunque la fase no se haya podido cerrar: lo que no se puede tolerar es que siga
        // diciendo EJECUTANDO cuando ya no hay nada corriendo.
        BatchOperationResult closed = await _batches
            .CloseExecutionAsync(interrupted.ExecutionId, BatchStatus.CANCELADO_POR_ANALISTA, cancellationToken)
            .ConfigureAwait(false);

        if (!closed.Succeeded)
        {
            _logger.LogError(
                "No se pudo dejar el lote {Codigo} cancelado por el analista. {Motivo}: {Detalle}",
                interrupted.BatchCode,
                closed.Outcome,
                closed.Detail);

            return closed;
        }

        if (!phase.Succeeded)
        {
            // El lote quedó descartado, que es lo que destraba la pantalla, pero su fase no se pudo cerrar: se
            // registra el motivo en lugar de decir que la cancelación falló cuando el lote sí quedó cancelado.
            _logger.LogWarning(
                "Lote {Codigo} cancelado por el analista, pero la fase {Fase} no se pudo cerrar. {Motivo}: {Detalle}",
                interrupted.BatchCode,
                interrupted.PhaseToClose,
                phase.Outcome,
                phase.Detail);
        }

        _logger.LogInformation(
            "Lote {Codigo}: la corrida interrumpida se canceló por el analista; la fase {Fase} quedó cancelada y " +
            "el lote se descarta",
            interrupted.BatchCode,
            interrupted.PhaseToClose?.ToString() ?? "sin fase que cerrar");

        return BatchOperationResult.Success;
    }

    /// <inheritdoc />
    public void MarkRunning(int executionId) => _liveRuns.MarkRunning(executionId);

    /// <inheritdoc />
    public void MarkStopped(int executionId) => _liveRuns.MarkStopped(executionId);

    /// <summary>
    /// Cierra la fase donde la corrida se detuvo, con su avance, su código y su motivo. Una fase ya cerrada no se
    /// reabre: el cierre repetido informa sin tocar la fila (Anexo F.6).
    /// </summary>
    private Task<BatchOperationResult> ClosePhaseAsync(
        InterruptedExecution interrupted,
        int phase,
        CancellationToken cancellationToken) =>
        _phases.CloseAsync(
            interrupted.ExecutionId,
            phase,
            PhaseStatus.CANCELADA,
            interrupted.PhaseProcessedCount,
            interrupted.PhaseTotalCount,
            CancelErrorCode,
            interrupted.PhaseWasRunning ? CancelReasonRunning : CancelReasonNotStarted,
            cancellationToken);

    /// <summary>
    /// Arma el punto donde la corrida se detuvo: la fase que estaba en ejecución o, si murió entre una fase y la
    /// siguiente, la primera que no llegó a completarse. Así la cancelación dice dónde se cortó y no lo inventa.
    /// </summary>
    private static InterruptedExecution Describe(BatchStateSnapshot batch, ExecutionSnapshot execution)
    {
        PhaseSnapshot? inProgress = execution.Phases
            .FirstOrDefault(item => item.Status == PhaseStatus.EN_EJECUCION);

        PhaseSnapshot? next = execution.Phases
            .Where(item => item.Status != PhaseStatus.COMPLETADA)
            .OrderBy(item => item.Phase)
            .FirstOrDefault();

        PhaseSnapshot? target = inProgress ?? next;

        return new InterruptedExecution(
            execution.ExecutionId,
            batch.BatchId,
            batch.Code,
            execution.Number,
            execution.StartedAtUtc,
            execution.Phases.Count(item => item.Status == PhaseStatus.COMPLETADA),
            target?.Phase,
            inProgress is not null,
            target?.ProcessedCount ?? 0,
            target?.TotalCount);
    }
}
