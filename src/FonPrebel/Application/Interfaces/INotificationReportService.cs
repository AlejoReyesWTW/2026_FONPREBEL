using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Pedido del informe de notificaciones de un lote. Las fases y el momento de generación son opcionales: el
/// pedido que no los trae produce el informe sin bloque de fases y con la hora en que se arma (S128).
/// </summary>
public sealed record NotificationReportRequest(
    string BatchCode,
    int PeriodYear,
    int PeriodMonth,
    string? OutputFolder,
    IReadOnlyList<BatchRecipient> Recipients,
    IReadOnlyList<NotificationReportPhaseSource>? Phases = null,
    DateTime? GeneratedAt = null);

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

    /// <summary>
    /// S121 (T69): ruta del informe del lote cuando ya está escrito en la carpeta del lote; nula si todavía no
    /// existe o si falta la carpeta de salida configurada. No escribe nada: es la consulta que evita volver a
    /// escribir un informe que ya está.
    /// </summary>
    string? FindExistingPath(string batchCode, int periodYear, int periodMonth, string? outputFolder);

    /// <summary>Arma y, con carpeta de salida, escribe el informe del lote.</summary>
    NotificationReportResult Generate(NotificationReportRequest request);
}
