using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Infrastructure.Database;

/// <summary>
/// §2.28 regla 10: la ruta del respaldo que usó la escritura de la PLANILLA, con la ruta original del archivo.
/// </summary>
/// <remarks>
/// Vive en su propio archivo porque <c>BatchStore</c> está en el límite de 400 líneas de S2. Es la misma clase —una
/// parte de ella— y comparte la factoría de contextos y el registro de fallos de almacenamiento.
/// </remarks>
public sealed partial class BatchStore
{
    /// <summary>
    /// Guarda la ruta del respaldo verificado que usó la escritura de la PLANILLA, con la ruta original del archivo
    /// (§2.28 regla 10). Es un dato de la ejecución, así que se escribe en su fila y sobrevive al cierre de la
    /// ventana: sin él la restauración sería una adivinanza entre varios respaldos del mismo nombre.
    /// </summary>
    public async Task<BatchOperationResult> SetPlanillaRestorePointAsync(
        int executionId,
        string planillaPath,
        string backupPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(planillaPath) || string.IsNullOrWhiteSpace(backupPath))
        {
            return BatchOperationResult.Failed(
                BatchOutcome.InvalidData,
                "La restauración necesita la ruta de la PLANILLA y la del respaldo que usó su escritura.");
        }

        try
        {
            await using AppDbContext context = await _contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);

            BatchExecution? execution = await context.BatchExecutions
                .SingleOrDefaultAsync(item => item.Id == executionId, cancellationToken)
                .ConfigureAwait(false);

            if (execution is null)
            {
                return BatchOperationResult.Failed(
                    BatchOutcome.ExecutionNotFound,
                    $"No existe la ejecución {executionId}.");
            }

            execution.PlanillaPath = planillaPath.Trim();
            execution.PlanillaBackupPath = backupPath.Trim();

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            return BatchOperationResult.Success;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStorageFailure(exception, "guardar el respaldo de la PLANILLA");

            return BatchOperationResult.Failed(
                BatchOutcome.StorageUnavailable,
                "La base local no está accesible o no está migrada; no se modificó nada.");
        }
    }
}
