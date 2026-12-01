using FonPrebel.Domain.Enums;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// T3 y Anexo F.7: detecta y cancela la corrida que quedó en <c>EJECUTANDO</c> sin ningún proceso vivo, y lleva
/// el registro de las corridas vivas de esta sesión.
/// </summary>
/// <remarks>
/// <para>
/// La detección es una regla sobre el estado ya leído —no consulta la base—, así que la pantalla puede decidirla
/// en el mismo momento en que pinta el lote y no hay dos lecturas que puedan contradecirse. La cancelación sí
/// escribe: cierra la fase donde la corrida se detuvo y deja el lote descartado como
/// <see cref="BatchStatus.CANCELADO_POR_ANALISTA"/>, igual que el botón de cancelar de una corrida viva (§2.27).
/// </para>
/// <para>
/// Ni la detección ni la cancelación reanudan nada: la reanudación valida las huellas con
/// <see cref="IBatchResumeService"/> y la decide el analista (Anexo F.7 y F.9).
/// </para>
/// </remarks>
public interface IInterruptedExecutionService
{
    /// <summary>
    /// Devuelve la corrida interrumpida del lote activo, o nulo si no la hay, si el lote no está ejecutándose o si
    /// su corrida sigue viva en esta sesión. No escribe nada.
    /// </summary>
    InterruptedExecution? Detect(BatchStateSnapshot? activeBatch);

    /// <summary>
    /// Cancela la corrida interrumpida: cierra la fase donde se detuvo como cancelada, con su motivo, y deja el
    /// lote y su ejecución en <see cref="BatchStatus.CANCELADO_POR_ANALISTA"/> para que se descarten (§2.27).
    /// </summary>
    Task<BatchOperationResult> CancelAsync(
        InterruptedExecution interrupted,
        CancellationToken cancellationToken = default);

    /// <summary>Registra que la corrida de esa ejecución está viva en esta sesión.</summary>
    void MarkRunning(int executionId);

    /// <summary>Deja de considerarla viva: terminó, se canceló o falló.</summary>
    void MarkStopped(int executionId);
}

/// <summary>
/// T3: una corrida que quedó marcada como <c>EJECUTANDO</c> sin ningún proceso que la esté haciendo, con el punto
/// donde se detuvo. Es lo que la pantalla necesita para ofrecer las dos salidas del Anexo F.10 —reanudar
/// validando las huellas o cancelar— sin que nadie tenga que abrir SQLite.
/// </summary>
/// <param name="ExecutionId">Ejecución interrumpida.</param>
/// <param name="BatchId">Lote al que pertenece.</param>
/// <param name="BatchCode">Identificador legible del lote.</param>
/// <param name="ExecutionNumber">Número de ejecución dentro del lote.</param>
/// <param name="StartedAtUtc">Cuándo se inició la ejecución.</param>
/// <param name="CompletedPhases">Cuántas fases alcanzaron a quedar completadas.</param>
/// <param name="PhaseToClose">Fase donde se detuvo: la que estaba en curso o la primera que no llegó a empezar.</param>
/// <param name="PhaseWasRunning">Indica si la fase donde se detuvo estaba en ejecución.</param>
/// <param name="PhaseProcessedCount">Lo que esa fase alcanzó a procesar.</param>
/// <param name="PhaseTotalCount">El universo de esa fase, si se conocía.</param>
public sealed record InterruptedExecution(
    int ExecutionId,
    int BatchId,
    string BatchCode,
    int ExecutionNumber,
    DateTime StartedAtUtc,
    int CompletedPhases,
    int? PhaseToClose,
    bool PhaseWasRunning,
    int PhaseProcessedCount,
    int? PhaseTotalCount)
{
    /// <summary>Indica si se conoce la fase donde la corrida se detuvo.</summary>
    public bool HasPhaseToClose => PhaseToClose is not null;
}
