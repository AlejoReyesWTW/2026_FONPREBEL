using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Application.Services;

/// <summary>
/// S9 y S10 (§2.24.5): valida y registra el estado y las horas de una fase de la ejecución. Las cinco fases
/// existen desde que nace el lote, así que esta pieza nunca crea filas: sólo completa la que corresponde.
/// </summary>
/// <remarks>
/// La validación vive acá y no en el almacén: un número de fase fuera de 1 a 5, un avance negativo, un estado
/// que no es de cierre o un fallo sin código se rechazan como <see cref="BatchOutcome.InvalidData"/> y no se
/// guarda nada. El motivo se recorta a <see cref="IPhaseExecutionService.MaxErrorLength"/>.
/// </remarks>
public sealed class PhaseExecutionService : IPhaseExecutionService
{
    /// <summary>Códigos de error más largos que esto no son códigos: se recortan como el motivo.</summary>
    public const int MaxErrorCodeLength = 40;

    private readonly IPhaseExecutionStore _store;
    private readonly ILogger<PhaseExecutionService> _logger;

    public PhaseExecutionService(IPhaseExecutionStore store, ILogger<PhaseExecutionService> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(logger);

        _store = store;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<BatchOperationResult> StartAsync(
        int executionId,
        int phase,
        int? totalCount,
        CancellationToken cancellationToken = default)
    {
        if (!IsPhase(phase))
        {
            return Task.FromResult(Rejected("La fase va de 1 a 5."));
        }

        if (totalCount is < 0)
        {
            return Task.FromResult(Rejected("El universo de la fase no puede ser negativo."));
        }

        return _store.StartAsync(executionId, phase, totalCount, cancellationToken);
    }

    /// <inheritdoc />
    public Task<BatchOperationResult> CloseAsync(
        int executionId,
        int phase,
        PhaseStatus status,
        int processedCount,
        int? totalCount,
        string? errorCode,
        string? errorMessage,
        CancellationToken cancellationToken = default)
    {
        if (!IsPhase(phase))
        {
            return Task.FromResult(Rejected("La fase va de 1 a 5."));
        }

        if (status is not (PhaseStatus.COMPLETADA or PhaseStatus.FALLIDA or PhaseStatus.CANCELADA))
        {
            return Task.FromResult(Rejected("Una fase se cierra como completada, fallida o cancelada."));
        }

        if (processedCount < 0 || totalCount is < 0)
        {
            return Task.FromResult(Rejected("El avance de la fase no puede ser negativo."));
        }

        string? code = Trimmed(errorCode, MaxErrorCodeLength);

        if (status == PhaseStatus.FALLIDA && code is null)
        {
            return Task.FromResult(Rejected("Una fase que falla se registra con su código de error."));
        }

        return _store.CloseAsync(
            executionId,
            phase,
            status,
            processedCount,
            totalCount,
            code,
            Trimmed(errorMessage, IPhaseExecutionService.MaxErrorLength),
            cancellationToken);
    }

    /// <summary>Una fase del proceso mensual: de 1 a 5 (§3 del spec).</summary>
    private static bool IsPhase(int phase) => phase >= 1 && phase <= 5;

    /// <summary>Recorta el texto y lo deja nulo cuando queda vacío.</summary>
    private static string? Trimmed(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string trimmed = text.Trim();

        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private BatchOperationResult Rejected(string detail)
    {
        _logger.LogWarning("Fase sin registrar: {Motivo}", detail);

        return BatchOperationResult.Failed(BatchOutcome.InvalidData, detail);
    }
}
