using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Application.Services;

/// <summary>
/// Servicio del informe de notificaciones de la fase 5 (T67, S119; T79; S143): arma las dos tablas —notificados y
/// no notificados— y, con carpeta de salida configurada, escribe el Excel en la carpeta del lote —la misma de sus
/// PDFs y de su respaldo, resuelta por <see cref="BatchFolderResolver"/> con la fecha de creación del lote— con el
/// nombre acordado.
/// </summary>
public sealed class NotificationReportService : INotificationReportService
{
    /// <summary>Prefijo del nombre del archivo del informe.</summary>
    public const string FilePrefix = "Informe de notificaciones";

    /// <summary>
    /// S145: frase exacta con la que el informe dice que un destinatario no salió ni en el segundo intento. Va en la
    /// hoja «No notificados» con su motivo; la bitácora escribe la misma frase, nunca la dirección de correo.
    /// </summary>
    public const string SecondAttemptNotSentPrefix = "no se pudo enviar después del segundo intento";

    /// <summary>S145: intentos a partir de los cuales un destinatario sin enviar ya pasó por el segundo intento.</summary>
    private const int SecondAttempt = 2;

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
    public string? FindExistingPath(string batchCode, DateTime batchCreatedAtUtc, string? outputFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchCode);

        // Sin carpeta de salida configurada el informe no se escribe en ninguna parte: no hay nada que buscar.
        if (string.IsNullOrWhiteSpace(outputFolder))
        {
            return null;
        }

        string folder = BatchFolderResolver.BatchFolder(
            outputFolder.Trim(),
            batchCreatedAtUtc.ToLocalTime(),
            batchCode);
        string path = Path.Combine(folder, FileName(batchCode));

        return File.Exists(path) ? path : null;
    }

    /// <inheritdoc />
    public NotificationReport BuildTables(NotificationReportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        NotificationReport report = NotificationReportData.Build(
            request.BatchCode,
            request.Recipients,
            request.PeriodYear,
            request.PeriodMonth,
            request.GeneratedAt);

        return WithSecondAttemptRemark(report, request.Recipients);
    }

    /// <inheritdoc />
    public NotificationReportResult WriteReport(NotificationReportRequest request, NotificationReport report)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(report);

        string fileName = FileName(request.BatchCode);

        // S119(5): sin carpeta de salida configurada el informe queda en el historial y no se escribe archivo.
        if (string.IsNullOrWhiteSpace(request.OutputFolder))
        {
            return new NotificationReportResult(report, fileName, Path: null, Written: false);
        }

        // S143: la carpeta sale de la fecha de creación del lote, no de la hora en que se escribe el informe.
        string folder = BatchFolderResolver.BatchFolder(
            request.OutputFolder.Trim(),
            request.BatchCreatedAtUtc.ToLocalTime(),
            request.BatchCode);

        Directory.CreateDirectory(folder);

        string path = Path.Combine(folder, fileName);
        _writer.Write(path, report);

        return new NotificationReportResult(report, fileName, path, Written: true);
    }

    /// <inheritdoc />
    public NotificationReportResult Generate(NotificationReportRequest request) =>
        WriteReport(request, BuildTables(request));

    /// <summary>
    /// S145: el destinatario que ya pasó por el segundo intento y sigue sin salir queda dicho en la hoja «No
    /// notificados» con la frase exacta y su motivo. Los demás quedan como los dejó el armado.
    /// </summary>
    private static NotificationReport WithSecondAttemptRemark(
        NotificationReport report,
        IReadOnlyList<BatchRecipient> recipients)
    {
        Dictionary<string, BatchRecipient> byCedula = [];

        foreach (BatchRecipient recipient in recipients)
        {
            byCedula[recipient.Cedula?.Trim() ?? string.Empty] = recipient;
        }

        List<NotificationReportNotNotifiedRow> rows = [];

        foreach (NotificationReportNotNotifiedRow row in report.NotNotified)
        {
            bool secondAttempt = byCedula.TryGetValue(row.Cedula, out BatchRecipient? recipient)
                && recipient.SendAttemptCount >= SecondAttempt
                && recipient.SendStatus is SendStatus.FALLIDO or SendStatus.INCIERTO;

            rows.Add(secondAttempt ? row with { Motivo = SecondAttemptReason(row.Motivo) } : row);
        }

        return report with { NotNotified = rows };
    }

    /// <summary>El motivo con la frase del segundo intento delante, sin repetirla si el motivo no existe.</summary>
    private static string SecondAttemptReason(string motivo) =>
        string.IsNullOrWhiteSpace(motivo) || motivo == NotificationReportData.NoReason
            ? $"{SecondAttemptNotSentPrefix}."
            : $"{SecondAttemptNotSentPrefix}: {motivo.Trim()}";
}
