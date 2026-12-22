using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels.History;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// S121, S130 y S158 (spec 0.56, §2.12.2 y §2.31): las dos únicas acciones de la fila del Historial. Descargar el
/// informe del lote <b>abre la carpeta de reportes donde el informe ya está escrito</b> —nunca lo genera
/// bajo demanda—; el botón está inactivo mientras el informe no exista y la pantalla lo comprueba en el disco en
/// cada carga y cada refresco. Cancelar un lote no terminal cierra su última ejecución y el lote como
/// <see cref="BatchStatus.CANCELADO_POR_ANALISTA"/> sin borrar ni mover la PLANILLA ni los PDFs.
/// </summary>
public sealed partial class HistoryViewModel
{
    private const string ReportTitle = "Descargar reporte del lote";
    private const string CancelTitle = "Cancelar lote";

    private readonly IAppConfigurationStore? _configuration;
    private readonly INotificationReportService? _notificationReport;
    private readonly IFolderOpener _folderOpener;
    private readonly IBatchStateQuery? _stateQuery;
    private readonly IBatchService? _batches;
    private readonly ILiveRunRegistry? _liveRuns;
    private readonly IConfirmationDialog? _confirmation;

    /// <summary>
    /// S121 y S158: abre la carpeta de la ruta de informes donde el informe del lote ya está escrito. Si el informe
    /// no está listo no se genera nada: se avisa con palabras, sin tocar el lote.
    /// </summary>
    /// <remarks>
    /// Los mensajes no muestran nombres de excepciones (R1-StepNameExposure) ni datos del negocio.
    /// </remarks>
    private async Task DownloadReportAsync(HistoryBatchRow row)
    {
        if (_disposed || row is null || _configuration is null || _notificationReport is null)
        {
            return;
        }

        try
        {
            // S163: la ruta de reportes configurada manda; sin ella el informe vive en la subcarpeta «Reportes» de
            // la raíz de salida —o de la salida local—, así que siempre hay una carpeta donde buscarlo.
            string reportsFolder = await ReadReportsFolderAsync().ConfigureAwait(true);

            // S143 y S158: la carpeta del informe sale de la fecha de creación del lote, dentro de la ruta de
            // reportes y no de la carpeta del lote.
            DateTime createdAtUtc = await ReadBatchCreatedAtUtcAsync(row.BatchId).ConfigureAwait(true)
                ?? DateTime.UtcNow;
            string? existing = _notificationReport.FindExistingPath(row.Code, createdAtUtc, reportsFolder);

            if (existing is null)
            {
                Notify(
                    ReportTitle,
                    $"El informe del lote {row.Code} todavía no está listo: no hay un informe escrito en la " +
                    "carpeta de reportes. No se generó nada.");

                return;
            }

            OpenReportFolder(existing, row.Code);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Notify(
                ReportTitle,
                $"No se pudo abrir el informe del lote {row.Code}. No se modificó el lote.");
        }
    }

    /// <summary>
    /// S158 (§2.12.2): publica en cada fila si su informe existe y está terminado, para habilitar o dejar inactivo
    /// el botón de descargar reporte. Se consulta al disco —<see cref="INotificationReportService.FindExistingPath"/>
    /// con la ruta de informes configurada— en cada carga y en cada refresco de la página. Una consulta que falla no
    /// tumba la lista: el botón queda inactivo, que es lo que no promete nada.
    /// </summary>
    private async Task RefreshReportAvailabilityAsync()
    {
        if (_disposed)
        {
            return;
        }

        string reportsFolder;

        try
        {
            reportsFolder = await ReadReportsFolderAsync().ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Sin ruta no se promete nada: se consulta la subcarpeta local, donde el informe no suele estar.
            _ = exception;
            reportsFolder = LocalReportesFolder();
        }

        foreach (HistoryBatchRow row in Batches)
        {
            bool ready = false;

            if (_notificationReport is not null && !_disposed)
            {
                try
                {
                    DateTime? createdAtUtc = await ReadBatchCreatedAtUtcAsync(row.BatchId).ConfigureAwait(true);
                    ready = createdAtUtc is DateTime created
                        && _notificationReport.FindExistingPath(row.Code, created, reportsFolder) is not null;
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    _ = exception;
                }
            }

            row.SetReportAvailability(ready);
        }
    }

    /// <summary>
    /// S130: cierra el lote no terminal —sea cual sea su estado—, con la confirmación del analista y sin tocar
    /// archivos. La última ejecución y el lote quedan como <see cref="BatchStatus.CANCELADO_POR_ANALISTA"/> y la
    /// fila se refresca para que el lote deje de aparecer como trabajo pendiente.
    /// </summary>
    private async Task CancelBatchAsync(HistoryBatchRow row)
    {
        if (_disposed || row is null || _confirmation is null || _stateQuery is null || _batches is null)
        {
            return;
        }

        try
        {
            BatchStateSnapshot? snapshot = await _stateQuery.GetBatchAsync(row.BatchId).ConfigureAwait(true);
            ExecutionSnapshot? target = snapshot?.LastExecution;

            if (snapshot is null || target is null || BatchStatusRules.IsTerminal(snapshot.Status))
            {
                Notify(CancelTitle, $"El lote {row.Code} ya no está abierto: no se modificó nada.");
                await RefreshAfterActionAsync(row.Code).ConfigureAwait(true);

                return;
            }

            // Anexo F.7 y F.10: la corrida viva se detiene desde la pantalla Ejecución, no desde el Historial.
            if (_liveRuns?.IsRunning(target.ExecutionId) == true)
            {
                Notify(
                    CancelTitle,
                    $"El lote {row.Code} se está ejecutando en esta sesión. Cancélalo desde la pantalla Ejecución.");

                return;
            }

            // Sólo se pide confirmación cuando hay algo que cerrar: se dice qué va a pasar y qué se conserva.
            if (!_confirmation.Confirm(
                    CancelTitle,
                    $"Se cerrará la última ejecución del lote {row.Code} y el lote quedará como " +
                    "CANCELADO_POR_ANALISTA. No se borra ni se mueve nada: la PLANILLA y los PDFs se conservan donde están.",
                    "Cancelar lote",
                    "Dejar el lote como está"))
            {
                return;
            }

            BatchOperationResult closed = await _batches
                .CloseExecutionAsync(target.ExecutionId, BatchStatus.CANCELADO_POR_ANALISTA)
                .ConfigureAwait(true);

            if (!closed.Succeeded)
            {
                Notify(
                    CancelTitle,
                    $"No se pudo cancelar el lote {row.Code}: " +
                    $"{closed.Detail ?? closed.Outcome.ToString()}. No se modificó nada.");

                return;
            }

            Notify(
                CancelTitle,
                $"El lote {row.Code} quedó como CANCELADO_POR_ANALISTA: su ejecución se cerró y el lote ya no se carga " +
                "ni se procesa. No se borró ni se movió nada: la PLANILLA y los PDFs siguen donde estaban.");

            await RefreshAfterActionAsync(row.Code).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Notify(
                CancelTitle,
                $"No se pudo cancelar el lote {row.Code}. No se modificó nada.");
        }
    }

    /// <summary>Abre la carpeta donde quedó el informe; si no se puede abrir, lo dice con la ruta.</summary>
    private void OpenReportFolder(string reportPath, string batchCode)
    {
        string folder = Path.GetDirectoryName(reportPath) ?? reportPath;

        if (!_folderOpener.Open(folder))
        {
            Notify(
                ReportTitle,
                $"El informe del lote {batchCode} está en {folder}, pero no se pudo abrir la carpeta.");
        }
    }

    /// <summary>
    /// S143: la fecha de creación del lote, leída de la base. Es la que resuelve la carpeta del lote —año, mes en
    /// letras y día de la ejecución—, no el mes del período ni la hora de la descarga.
    /// </summary>
    private async Task<DateTime?> ReadBatchCreatedAtUtcAsync(int batchId)
    {
        if (_stateQuery is null)
        {
            return null;
        }

        BatchStateSnapshot? snapshot = await _stateQuery.GetBatchAsync(batchId).ConfigureAwait(true);

        return snapshot?.CreatedAtUtc;
    }

    /// <summary>
    /// S163 (spec 0.59, reglas 1, 3 y 5): la raíz de los reportes, resuelta en un solo lugar por
    /// <see cref="BatchFolderResolver.ReportsRoot"/>: la ruta configurada por el analista y, sin ella, la subcarpeta
    /// <c>Reportes</c> de la carpeta de salida o, si tampoco hay, de la salida local de la aplicación
    /// (<c>%LOCALAPPDATA%\FonPrebel\Salida</c>). Nunca vuelve vacía: con la regla de la raíz siempre hay un lugar
    /// donde quedó el informe.
    /// </summary>
    private async Task<string> ReadReportsFolderAsync()
    {
        string? configured = null;
        string? outputFolder = null;

        if (_configuration is not null)
        {
            ConfigurationReadResult<string> configuredResult = await _configuration
                .ReadTextAsync(AppConfigurationKeys.ReportsFolder)
                .ConfigureAwait(true);
            ConfigurationReadResult<string> outputResult = await _configuration
                .ReadTextAsync(AppConfigurationKeys.OutputFolder)
                .ConfigureAwait(true);

            configured = configuredResult.Succeeded ? configuredResult.Value : null;
            outputFolder = outputResult.Succeeded ? outputResult.Value : null;
        }

        return BatchFolderResolver.ReportsRoot(configured, outputFolder, LocalOutputRoot())
            ?? LocalReportesFolder();
    }

    /// <summary>La salida local de la aplicación: la misma raíz por omisión de <see cref="AppPaths"/> (S163).</summary>
    private static string LocalOutputRoot() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        AppPaths.ApplicationFolderName,
        AppPaths.SalidaFolderName);

    /// <summary>La subcarpeta de los reportes de la salida local, último lugar donde buscar el informe (S163).</summary>
    private static string LocalReportesFolder() =>
        Path.Combine(LocalOutputRoot(), BatchFolderResolver.ReportsFolderName);

    /// <summary>
    /// R3-001: vuelve a consultar la página después de una acción. Si la vista ya se liberó no se recarga nada y,
    /// si la consulta falla, el analista se entera: la acción ya quedó guardada y la fila no puede quedar mintiendo.
    /// </summary>
    private async Task RefreshAfterActionAsync(string batchCode)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await LoadPageAsync(CurrentPage, NormalizeSearch(SearchText), showBusy: true).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Notify(
                CancelTitle,
                $"El cambio del lote {batchCode} quedó guardado, pero no se pudo actualizar la lista del Historial. " +
                "Vuelve a consultar la sección para ver el estado nuevo.");
        }
    }

    private void Notify(string title, string message) => _confirmation?.Acknowledge(title, message);
}
