using System.Globalization;
using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Application.Services;

/// <summary>
/// Descarte de una corrida cancelada por el analista (§2.28 regla 9).
/// </summary>
/// <remarks>
/// <para>
/// La aplicación no borra: mueve los PDFs ya generados a la carpeta de descartados, en dos carpetas —año y mes en
/// número de dos dígitos—, enumerando la del mes si ya existe, y dentro en la subcarpeta del código del lote
/// (S112); los marca <c>DESCARTADO</c> en la base apuntando a su ruta nueva, guarda una copia de la PLANILLA tal
/// como quedó escrita —con fecha y hora— en la carpeta del período, y recién entonces devuelve la PLANILLA a su
/// ruta y con su nombre original desde el respaldo que esa misma corrida verificó.
/// </para>
/// <para>
/// El respaldo se copia encima del original y se queda donde estaba (§2.28 regla 9): no se renombra ni se mueve,
/// porque puede hacer falta otra vez. El consolidado BASE no se toca nunca: la aplicación sólo abre para escribir
/// la PLANILLA.
/// </para>
/// <para>
/// Ningún fallo de un archivo se convierte en éxito: lo que no se pudo hacer vuelve en
/// <see cref="BatchDiscardResult.Problems"/> y la restauración se intenta igual. Si la corrida no llegó a
/// escribir, no hay respaldo y se informa que no hay nada que restaurar: el original nunca se tocó.
/// </para>
/// </remarks>
public sealed class BatchDiscardService : IBatchDiscardService
{
    /// <summary>Formato de la marca de tiempo de la copia de evidencia de la PLANILLA escrita.</summary>
    private const string StampFormat = "yyyy-MM-dd HH-mm-ss";

    private readonly IBatchRecipientService _recipients;
    private readonly IBatchStateQuery _state;
    private readonly ILogger<BatchDiscardService> _logger;

    public BatchDiscardService(
        IBatchRecipientService recipients,
        IBatchStateQuery state,
        ILogger<BatchDiscardService> logger)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(logger);

        _recipients = recipients;
        _state = state;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<BatchDiscardResult> DiscardAsync(
        BatchDiscardRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        List<string> problems = [];
        string periodFolder = DiscardedFolderPolicy.NextPeriodFolder(
            request.DiscardedFolder,
            request.PeriodYear,
            request.PeriodMonth);
        string batchFolder = DiscardedFolderPolicy.BatchFolder(periodFolder, request.BatchCode);

        (int moved, int marked) = await MovePdfsAsync(request, batchFolder, problems, cancellationToken)
            .ConfigureAwait(false);

        (string? evidence, string? restored, BatchDiscardRestore restore) =
            await RestorePlanillaAsync(request, periodFolder, problems, cancellationToken).ConfigureAwait(false);

        Log(request, moved, evidence, restored, restore, problems);

        return new BatchDiscardResult(
            moved,
            marked,
            evidence,
            restored,
            restore,
            problems.AsReadOnly());
    }

    /// <summary>
    /// §2.28 regla 9 y S112: mueve a la subcarpeta del lote dentro de los descartados los PDFs que la corrida
    /// generó y deja cada jubilado en <see cref="PdfStatus.DESCARTADO"/> apuntando a su ruta nueva.
    /// </summary>
    /// <returns>Cuántos archivos se movieron y cuántos jubilados quedaron marcados como descartados.</returns>
    private async Task<(int Moved, int Marked)> MovePdfsAsync(
        BatchDiscardRequest request,
        string batchFolder,
        List<string> problems,
        CancellationToken cancellationToken)
    {
        BatchOperationResult<IReadOnlyList<BatchRecipient>> listed =
            await _recipients.ListAsync(request.BatchId, cancellationToken).ConfigureAwait(false);

        if (!listed.Succeeded)
        {
            problems.Add($"No se pudo leer la lista de jubilados del lote: {listed.Detail ?? "la base local no respondió"}.");

            return (0, 0);
        }

        int moved = 0;
        int marked = 0;

        foreach (BatchRecipient recipient in listed.Value!.Where(HasDiscardablePdf))
        {
            string? destination = Move(recipient, batchFolder, problems);

            if (destination is not null)
            {
                moved++;
            }

            RecipientPdfUpdate update = new(request.BatchId, recipient.Cedula, PdfStatus.DESCARTADO, destination);

            BatchOperationResult stored = await _recipients
                .UpdatePdfStatusAsync(update, cancellationToken)
                .ConfigureAwait(false);

            if (stored.Succeeded)
            {
                marked++;
            }
            else
            {
                problems.Add(
                    $"No se pudo marcar DESCARTADO el PDF de un jubilado: {stored.Detail ?? "la base local no respondió"}.");
            }
        }

        return (moved, marked);
    }

    /// <summary>
    /// Mueve el archivo del jubilado a la subcarpeta del lote en los descartados y devuelve su ruta nueva. Un archivo que ya no está en
    /// la carpeta de salida se informa: el jubilado se marca igual, porque su PDF no vuelve a usarse.
    /// </summary>
    private static string? Move(BatchRecipient recipient, string batchFolder, List<string> problems)
    {
        string source = recipient.PdfPath!;
        string destination = Path.Combine(batchFolder, Path.GetFileName(source));

        if (string.Equals(
            Path.GetFullPath(source),
            Path.GetFullPath(destination),
            StringComparison.OrdinalIgnoreCase))
        {
            // Ya está en la carpeta de descartados: mover el archivo sobre si mismo lo perdería.
            return destination;
        }

        try
        {
            Directory.CreateDirectory(batchFolder);

            // Mover, no copiar: el PDF deja de estar en la carpeta de salida, que significa «PDFs de una corrida
            // que terminó» (§2.28 regla 9).
            File.Move(source, destination, overwrite: true);

            return destination;
        }
        catch (FileNotFoundException)
        {
            problems.Add(
                $"El PDF de un jubilado ya no estaba en la carpeta de salida: se marca DESCARTADO sin archivo nuevo.");

            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            problems.Add($"No se pudo mover un PDF a la carpeta de descartados: {Reason(exception)}.");

            return null;
        }
    }

    /// <summary>
    /// §2.28 reglas 9 y 10: guarda la PLANILLA escrita como evidencia y la devuelve a su ruta y con su nombre
    /// original desde el respaldo de esa corrida. Sin respaldo no hay nada que restaurar.
    /// </summary>
    private async Task<(string? Evidence, string? Restored, BatchDiscardRestore Restore)> RestorePlanillaAsync(
        BatchDiscardRequest request,
        string periodFolder,
        List<string> problems,
        CancellationToken cancellationToken)
    {
        PlanillaRestorePoint? point = await _state
            .FindPlanillaRestoreAsync(request.ExecutionId, cancellationToken)
            .ConfigureAwait(false);

        if (point is not { IsUsable: true })
        {
            // El respaldo se crea antes de escribir, así que su ausencia significa que el original nunca se tocó.
            return (null, null, BatchDiscardRestore.NothingToRestore);
        }

        string planilla = point.PlanillaPath!;
        string backup = point.BackupPath!;
        string? evidence = KeepEvidence(planilla, periodFolder, problems);

        if (!File.Exists(backup))
        {
            problems.Add(
                $"El respaldo de la PLANILLA que usó esta corrida ya no está en su carpeta: no se pudo restaurar {Path.GetFileName(planilla)}.");

            return (evidence, null, BatchDiscardRestore.Failed);
        }

        try
        {
            if (!File.Exists(planilla))
            {
                problems.Add(
                    $"La PLANILLA ya no estaba en su ruta: se restauró el respaldo en {planilla}.");
            }

            // Copiar encima del original y no renombrar el respaldo: queda donde estaba por si hace falta otra vez.
            File.Copy(backup, planilla, overwrite: true);

            return (evidence, planilla, BatchDiscardRestore.Restored);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            problems.Add($"No se pudo devolver la PLANILLA a su ruta: {Reason(exception)}.");

            return (evidence, null, BatchDiscardRestore.Failed);
        }
    }

    /// <summary>
    /// Copia la PLANILLA tal como quedó escrita, con fecha y hora en el nombre, directamente en la carpeta del
    /// período —sin subcarpeta de lote—. Es la evidencia de lo que la corrida hizo y se toma **antes** de tocar el
    /// original (§2.28 regla 9 y S112).
    /// </summary>
    private static string? KeepEvidence(string planilla, string periodFolder, List<string> problems)
    {
        if (!File.Exists(planilla))
        {
            problems.Add("No se pudo guardar la copia de la PLANILLA escrita: el archivo ya no estaba en su ruta.");

            return null;
        }

        try
        {
            Directory.CreateDirectory(periodFolder);

            string destination = NextFreeName(periodFolder, planilla);
            File.Copy(planilla, destination, overwrite: false);

            return destination;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            problems.Add($"No se pudo guardar la copia de la PLANILLA escrita: {Reason(exception)}.");

            return null;
        }
    }

    /// <summary>Nombre libre para la evidencia: el de la marca de tiempo y, si ya existe, el mismo con un contador.</summary>
    private static string NextFreeName(string folder, string source)
    {
        string stem = Path.GetFileNameWithoutExtension(source);
        string extension = Path.GetExtension(source);
        string stamp = DateTime.Now.ToString(StampFormat, CultureInfo.InvariantCulture);
        string name = $"{stem} - {stamp}{extension}";
        int counter = 2;

        while (File.Exists(Path.Combine(folder, name)))
        {
            name = $"{stem} - {stamp} ({counter}){extension}";
            counter++;
        }

        return Path.Combine(folder, name);
    }

    /// <summary>
    /// Un jubilado tiene PDF que descartar cuando la corrida le generó el archivo. Un jubilado sin documento, o uno
    /// que ya estaba descartado, no se toca: mover dos veces el mismo archivo no es descartar, es perderlo.
    /// </summary>
    private static bool HasDiscardablePdf(BatchRecipient recipient) =>
        recipient.PdfStatus != PdfStatus.DESCARTADO
        && (recipient.PdfStatus == PdfStatus.GENERADO
            || (!string.IsNullOrWhiteSpace(recipient.PdfPath) && File.Exists(recipient.PdfPath)));

    private void Log(
        BatchDiscardRequest request,
        int marked,
        string? evidence,
        string? restored,
        BatchDiscardRestore restore,
        IReadOnlyList<string> problems)
    {
        _logger.LogInformation(
            "Lote {Codigo} descartado: {Marcados} PDF(s) en la carpeta de descartados, evidencia {Evidencia}, " +
            "restauración {Restauracion}{Destino}",
            request.BatchCode,
            marked,
            evidence is null ? "no guardada" : "guardada",
            restore,
            restored is null ? string.Empty : $" en {restored}");

        foreach (string problem in problems)
        {
            _logger.LogWarning("Lote {Codigo} descartado con un pendiente: {Motivo}", request.BatchCode, problem);
        }
    }

    private static string Reason(Exception exception) => exception switch
    {
        UnauthorizedAccessException => "no hay permiso para escribir en esa carpeta",
        DirectoryNotFoundException => "la carpeta ya no existe",
        _ => "el archivo puede estar abierto en otro programa o la carpeta no admite escritura",
    };
}
