using FonPrebel.Domain.Enums;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Registro del estado y de las horas de cada fase (S9, S10, §2.24.5): valida lo que se va a guardar y deja la
/// persistencia en <see cref="IPhaseExecutionStore"/>.
/// </summary>
/// <remarks>
/// <para>
/// Los estados de cierre son <see cref="PhaseStatus.COMPLETADA"/>, <see cref="PhaseStatus.FALLIDA"/> y
/// <see cref="PhaseStatus.CANCELADA"/>: una fase no se cierra "pendiente" ni "en ejecución". Una fase que falla
/// se registra con su código y su motivo, porque el motivo es lo que el analista lee después.
/// </para>
/// <para>
/// El motivo se guarda en español, sin credenciales, tokens ni contenido de archivos, y recortado a
/// <see cref="MaxErrorLength"/>: lo que no cabe no se escribe a medias.
/// </para>
/// </remarks>
public interface IPhaseExecutionService
{
    /// <summary>Largo máximo del motivo guardado en <c>LastErrorMessage</c>.</summary>
    const int MaxErrorLength = 1000;

    /// <summary>Marca la fase en ejecución y le deja su hora de inicio y su universo.</summary>
    Task<BatchOperationResult> StartAsync(
        int executionId,
        int phase,
        int? totalCount,
        CancellationToken cancellationToken = default);

    /// <summary>Cierra la fase con su resultado, su avance y sus horas; con un fallo, con su código y su motivo.</summary>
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
