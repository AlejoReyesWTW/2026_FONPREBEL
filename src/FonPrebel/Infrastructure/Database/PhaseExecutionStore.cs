using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Infrastructure.Database;

/// <summary>
/// Persistencia de las horas y el estado de cada fase (§3.3 del diseño de datos, §2.24.5). Cada operación abre
/// su propio contexto desde la factoría (S3) y completa la fila que el lote ya creó, sin crear ninguna.
/// </summary>
/// <remarks>
/// <para>
/// La fila se busca por <c>(BatchExecutionId, Phase)</c>. Una fila cerrada —completada, fallida o cancelada— no
/// se reabre ni cambia de resultado: repetir el cierre informa éxito y no mueve las horas guardadas, así que un
/// reintento no cierra dos veces ni convierte un fallo en un éxito.
/// </para>
/// <para>
/// Una base inaccesible o sin migrar se informa como <see cref="BatchOutcome.StorageUnavailable"/> y nunca como
/// una excepción hacia la pantalla (obligación heredada de A3 y A4).
/// </para>
/// </remarks>
public sealed class PhaseExecutionStore : IPhaseExecutionStore
{
    /// <summary>Estados que dejan una fase cerrada: desde ahí no se vuelve a escribir.</summary>
    private static readonly PhaseStatus[] Closed =
    [
        PhaseStatus.COMPLETADA,
        PhaseStatus.FALLIDA,
        PhaseStatus.CANCELADA,
    ];

    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ILogger<PhaseExecutionStore> _logger;

    public PhaseExecutionStore(
        IDbContextFactory<AppDbContext> contextFactory,
        ILogger<PhaseExecutionStore> logger)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _contextFactory = contextFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<BatchOperationResult> StartAsync(
        int executionId,
        int phase,
        int? totalCount,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using AppDbContext context = await _contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);

            PhaseExecution? row = await FindAsync(context, executionId, phase, cancellationToken)
                .ConfigureAwait(false);

            if (row is null)
            {
                return Missing(executionId, phase);
            }

            if (Closed.Contains(row.Status))
            {
                return AlreadyClosed(executionId, phase, row.Status);
            }

            row.Status = PhaseStatus.EN_EJECUCION;
            row.StartedAtUtc ??= DateTime.UtcNow;
            row.TotalCount = totalCount ?? row.TotalCount;

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            return BatchOperationResult.Success;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStorageFailure(exception, "iniciar la fase");

            return BatchOperationResult.Failed(
                BatchOutcome.StorageUnavailable,
                "La base local no está accesible o no está migrada; no se guardó nada.");
        }
    }

    /// <inheritdoc />
    public async Task<BatchOperationResult> CloseAsync(
        int executionId,
        int phase,
        PhaseStatus status,
        int processedCount,
        int? totalCount,
        string? errorCode,
        string? errorMessage,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using AppDbContext context = await _contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);

            PhaseExecution? row = await FindAsync(context, executionId, phase, cancellationToken)
                .ConfigureAwait(false);

            if (row is null)
            {
                return Missing(executionId, phase);
            }

            if (Closed.Contains(row.Status))
            {
                return AlreadyClosed(executionId, phase, row.Status);
            }

            DateTime now = DateTime.UtcNow;

            row.Status = status;
            // Un cierre sin inicio registrado no deja la hora de fin sola: las dos horas quedan juntas.
            row.StartedAtUtc ??= now;
            row.FinishedAtUtc = now;
            row.ProcessedCount = processedCount;
            row.TotalCount = totalCount ?? row.TotalCount;
            row.LastErrorCode = errorCode;
            row.LastErrorMessage = errorMessage;

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            return BatchOperationResult.Success;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStorageFailure(exception, "cerrar la fase");

            return BatchOperationResult.Failed(
                BatchOutcome.StorageUnavailable,
                "La base local no está accesible o no está migrada; no se guardó nada.");
        }
    }

    private static Task<PhaseExecution?> FindAsync(
        AppDbContext context,
        int executionId,
        int phase,
        CancellationToken cancellationToken) =>
        context.PhaseExecutions.SingleOrDefaultAsync(
            row => row.BatchExecutionId == executionId && row.Phase == phase,
            cancellationToken);

    private static BatchOperationResult Missing(int executionId, int phase) =>
        BatchOperationResult.Failed(
            BatchOutcome.ExecutionNotFound,
            $"La ejecución {executionId} no tiene la fase {phase}: no se modificó nada.");

    /// <summary>Repetir el cierre no cambia el resultado guardado: se informa sin tocar la fila.</summary>
    private BatchOperationResult AlreadyClosed(int executionId, int phase, PhaseStatus status)
    {
        _logger.LogInformation(
            "Ejecución {Ejecucion}: la fase {Fase} ya está cerrada como {Estado}; no se cambió nada",
            executionId,
            phase,
            status);

        return BatchOperationResult.SuccessWith("La fase ya estaba cerrada: no se cambió nada.");
    }

    private void LogStorageFailure(Exception exception, string action) =>
        _logger.LogError(
            exception,
            "No se pudo {Action}: la base local no está accesible o no está migrada. No se guardó nada.",
            action);
}
