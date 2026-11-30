using FonPrebel.Domain.Enums;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Persistencia de las horas y el estado de cada fase dentro de una ejecución (§2.24.5, §3 fase 1 paso 6 y
/// fase 2 paso 9). La fila de la fase ya existe —la crea el lote con sus cinco fases— y acá sólo se completan
/// sus columnas: inicio, fin, estado, avance y motivo del error.
/// </summary>
/// <remarks>
/// <para>
/// La fila se resuelve por ejecución y número de fase. Una ejecución que no tiene esa fase se informa como
/// <see cref="BatchOutcome.ExecutionNotFound"/> y no se crea nada: las cinco fases las crea el lote.
/// </para>
/// <para>
/// Cerrar es seguro de repetir: una fila cerrada no vuelve a cerrarse, así que un reintento no mueve las horas
/// ni cambia el resultado guardado. En particular, una fase que quedó <see cref="PhaseStatus.FALLIDA"/> no se
/// convierte en <see cref="PhaseStatus.COMPLETADA"/>.
/// </para>
/// </remarks>
public interface IPhaseExecutionStore
{
    /// <summary>
    /// Marca la fase en <see cref="PhaseStatus.EN_EJECUCION"/> y le deja la hora de inicio y su universo. Una
    /// fase ya cerrada no se reabre: se informa éxito sin tocar lo guardado.
    /// </summary>
    /// <param name="executionId">Ejecución del lote a la que pertenece la fase.</param>
    /// <param name="phase">Número de fase, de 1 a 5.</param>
    /// <param name="totalCount">Universo de la fase; nulo mientras no se conozca.</param>
    /// <param name="cancellationToken">Cancelación de la operación.</param>
    Task<BatchOperationResult> StartAsync(
        int executionId,
        int phase,
        int? totalCount,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cierra la fase con su estado, su avance, la hora de fin y, cuando falla, su código y su motivo. Una fila
    /// ya cerrada se deja como está: no se vuelve a cerrar ni cambia de resultado.
    /// </summary>
    /// <param name="executionId">Ejecución del lote a la que pertenece la fase.</param>
    /// <param name="phase">Número de fase, de 1 a 5.</param>
    /// <param name="status">Estado de cierre: completada, fallida o cancelada.</param>
    /// <param name="processedCount">Avance de la fase al cerrarse.</param>
    /// <param name="totalCount">Universo de la fase; nulo si no se conoce.</param>
    /// <param name="errorCode">Código corto y estable del error; nulo cuando no hubo error.</param>
    /// <param name="errorMessage">Motivo en español para la interfaz y el log; nunca contiene secretos.</param>
    /// <param name="cancellationToken">Cancelación de la operación.</param>
    Task<BatchOperationResult> CloseAsync(
        int executionId,
        int phase,
        PhaseStatus status,
        int processedCount,
        int? totalCount,
        string? errorCode,
        string? errorMessage,
        CancellationToken cancellationToken = default);
}
