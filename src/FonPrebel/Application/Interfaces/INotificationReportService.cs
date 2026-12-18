using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Pedido del informe de notificaciones de un lote (T67, S119; T79). El momento de generación es opcional: el
/// pedido que no lo trae produce el informe con la hora en que se arma (S128). El informe son las dos tablas del
/// lote y nada más: no lleva bloque de fases.
/// </summary>
public sealed record NotificationReportRequest(
    string BatchCode,
    int PeriodYear,
    int PeriodMonth,
    string? OutputFolder,
    IReadOnlyList<BatchRecipient> Recipients,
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
