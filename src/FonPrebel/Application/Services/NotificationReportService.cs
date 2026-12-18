using System.IO;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Services;

/// <summary>
/// Servicio del informe de notificaciones de la fase 5 (T67, S119; T79): arma las dos tablas —notificados y no
/// notificados— y, con carpeta de salida configurada, escribe el Excel en la subcarpeta del lote —la misma de sus
/// PDFs— con el nombre acordado.
/// </summary>
public sealed class NotificationReportService : INotificationReportService
{
    /// <summary>Prefijo del nombre del archivo del informe.</summary>
    public const string FilePrefix = "Informe de notificaciones";

    private readonly INotificationReportWriter _writer;

    public NotificationReportService(INotificationReportWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        _writer = writer;
    }

    /// <inheritdoc />
    public string FileName(string batchCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchCode);

        return $"{FilePrefix} {batchCode.Trim()}.xlsx";
    }

    /// <inheritdoc />
    public string? FindExistingPath(string batchCode, int periodYear, int periodMonth, string? outputFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchCode);

        // Sin carpeta de salida configurada el informe no se escribe en ninguna parte: no hay nada que buscar.
        if (string.IsNullOrWhiteSpace(outputFolder))
        {
            return null;
        }

        string folder = PdfReportFiles.BatchFolder(outputFolder.Trim(), periodYear, periodMonth, batchCode);
        string path = Path.Combine(folder, FileName(batchCode));

        return File.Exists(path) ? path : null;
    }

    /// <inheritdoc />
    public NotificationReportResult Generate(NotificationReportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        NotificationReport report = NotificationReportData.Build(
            request.BatchCode,
            request.Recipients,
            request.PeriodYear,
            request.PeriodMonth,
            request.GeneratedAt);
        string fileName = FileName(request.BatchCode);

        // S119(5): sin carpeta de salida configurada el informe queda en el historial y no se escribe archivo.
        if (string.IsNullOrWhiteSpace(request.OutputFolder))
        {
            return new NotificationReportResult(report, fileName, Path: null, Written: false);
        }

        string folder = PdfReportFiles.BatchFolder(
            request.OutputFolder.Trim(),
            request.PeriodYear,
            request.PeriodMonth,
            request.BatchCode);

        Directory.CreateDirectory(folder);

        string path = Path.Combine(folder, fileName);
        _writer.Write(path, report);

        return new NotificationReportResult(report, fileName, path, Written: true);
    }
}
