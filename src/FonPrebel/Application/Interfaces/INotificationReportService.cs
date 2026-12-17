using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;

namespace FonPrebel.Application.Interfaces;

/// <summary>Pedido del informe de notificaciones de un lote.</summary>
public sealed record NotificationReportRequest(
    string BatchCode,
    int PeriodYear,
    int PeriodMonth,
    string? OutputFolder,
    IReadOnlyList<BatchRecipient> Recipients);

/// <summary>Resultado de generar el informe: datos, nombre y ruta cuando se escribió.</summary>
public sealed record NotificationReportResult(
    NotificationReport Report,
    string FileName,
    string? Path,
    bool Written);

/// <summary>Servicio de aplicación del informe de notificaciones de la fase 5 (T67, S119).</summary>
public interface INotificationReportService
{
    /// <summary>Nombre exacto del archivo del informe para el lote.</summary>
    string FileName(string batchCode);

    /// <summary>Arma y, con carpeta de salida, escribe el informe del lote.</summary>
    NotificationReportResult Generate(NotificationReportRequest request);
}
