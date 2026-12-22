using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels.History;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// S121 y S130 (T69 y T70): las dos únicas acciones que escriben desde el Historial. Descargar el informe del lote
/// reutiliza el servicio de la fase 5 y abre la carpeta del lote sin volver a escribir un informe que ya está;
/// cancelar un lote no terminal cierra su última ejecución y el lote como
/// <see cref="BatchStatus.CANCELADO_POR_ANALISTA"/> sin borrar ni mover la PLANILLA ni los PDFs.
/// </summary>
public sealed partial class HistoryViewModel
{
    private const string ReportTitle = "Descargar reporte del lote";
    private const string CancelTitle = "Cancelar lote";

    private readonly IAppConfigurationStore? _configuration;
    private readonly INotificationReportService? _notificationReport;
    private readonly IFolderOpener _folderOpener;
    private readonly IBatchRecipientService? _recipients;
    private readonly IBatchStateQuery? _stateQuery;
    private readonly IBatchService? _batches;
    private readonly ILiveRunRegistry? _liveRuns;
    private readonly IConfirmationDialog? _confirmation;

    /// <summary>
    /// S121 (T69): entrega el informe del lote y abre la carpeta donde quedó. Si el informe ya está escrito no se
    /// vuelve a escribir: se abre su carpeta. Lo que no se pueda hacer se avisa, nunca se calla.
    /// </summary>
    /// <remarks>
    /// R3-002: una pulsación en curso bloquea la siguiente en la misma fila, así dos clics rápidos no generan dos
    /// informes en paralelo. Los mensajes no muestran nombres de excepciones (R1-StepNameExposure).
    /// </remarks>
    private async Task DownloadReportAsync(HistoryBatchRow row)
    {
        if (_disposed || row is null || _configuration is null || _notificationReport is null)
        {
            return;
        }

        try
        {
            string? outputFolder = await ReadOutputFolderAsync().ConfigureAwait(true);

            if (string.IsNullOrWhiteSpace(outputFolder))
            {
                Notify(
                    ReportTitle,
                    $"No se generó el informe del lote {row.Code} porque falta la carpeta de salida. Configúrala en " +
                    "la pantalla Configuración, en la tarjeta «Carpeta de PDFs de salida».");

                return;
            }

            // S143: la carpeta del lote la resuelve el resolvedor con la fecha de creación del lote, no con su código
            // ni con el mes del período: el código ya no lleva el periodo.
            DateTime createdAtUtc = await ReadBatchCreatedAtUtcAsync(row.BatchId).ConfigureAwait(true)
                ?? DateTime.UtcNow;
            string? existing = _notificationReport.FindExistingPath(row.Code, createdAtUtc, outputFolder);

            if (existing is not null)
            {
                OpenReportFolder(existing, row.Code);

                return;
            }

            if (_recipients is null)
            {
                Notify(
                    ReportTitle,
                    $"No se pudo leer la lista de personas del lote {row.Code}: el informe no se generó.");

                return;
            }

            NotificationReportResult? result = await GenerateReportAsync(
                    row,
                    outputFolder,
                    createdAtUtc,
                    _recipients,
                    _notificationReport)
                .ConfigureAwait(true);

            if (result is not null)
            {
                OpenReportFolder(result.Path!, row.Code);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Notify(
                ReportTitle,
                $"No se pudo preparar el informe del lote {row.Code}. No se modificó el lote.");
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

    /// <summary>Escribe el informe del lote con el servicio de la fase 5; nulo cuando no se pudo escribir.</summary>
    private async Task<NotificationReportResult?> GenerateReportAsync(
        HistoryBatchRow row,
        string outputFolder,
        DateTime batchCreatedAtUtc,
        IBatchRecipientService recipients,
        INotificationReportService service)
    {
        BatchOperationResult<IReadOnlyList<BatchRecipient>> listed = await recipients
            .ListAsync(row.BatchId)
            .ConfigureAwait(true);

        if (!listed.Succeeded || listed.Value is null)
        {
            Notify(
                ReportTitle,
                $"No se pudo leer la lista de personas del lote {row.Code}: el informe no se generó.");

            return null;
        }

        NotificationReportRequest request = new(
            row.Code,
            row.PeriodYear,
            row.PeriodMonth,
            outputFolder,
            listed.Value,
            batchCreatedAtUtc);

        NotificationReportResult result = await Task
            .Run(() => service.Generate(request))
            .ConfigureAwait(true);

        if (!result.Written || result.Path is null)
        {
            Notify(ReportTitle, $"El informe del lote {row.Code} no se pudo escribir en la carpeta de salida.");

            return null;
        }

        return result;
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

    private async Task<string?> ReadOutputFolderAsync()
    {
        if (_configuration is null)
        {
            return null;
        }

        ConfigurationReadResult<string> result = await _configuration
            .ReadTextAsync(AppConfigurationKeys.OutputFolder)
            .ConfigureAwait(true);

        return result.Succeeded ? result.Value : null;
    }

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
