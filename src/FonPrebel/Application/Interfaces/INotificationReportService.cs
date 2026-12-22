using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Pedido del informe de notificaciones de un lote (T67, S119; T79; S143). El momento de generación es opcional:
/// el pedido que no lo trae produce el informe con la hora en que se arma (S128). El informe son las dos tablas del
/// lote y nada más: no lleva bloque de fases.
/// </summary>
/// <param name="BatchCode">Código del lote: nombra el archivo y la carpeta.</param>
/// <param name="PeriodYear">Año del período que se escribe en el informe.</param>
/// <param name="PeriodMonth">Mes del período que se escribe en el informe.</param>
/// <param name="OutputFolder">Carpeta de salida configurada; vacía deja el informe sin archivo.</param>
/// <param name="Recipients">Personas del lote con su estado de envío.</param>
/// <param name="BatchCreatedAtUtc">
/// Fecha de creación del lote en UTC: con ella, y no con la hora en que se escribe, se resuelve la carpeta del
/// lote —año, mes en letras y día de la ejecución (S143).
/// </param>
/// <param name="GeneratedAt">Momento del informe; nulo usa la hora del equipo.</param>
public sealed record NotificationReportRequest(
    string BatchCode,
    int PeriodYear,
    int PeriodMonth,
    string? OutputFolder,
    IReadOnlyList<BatchRecipient> Recipients,
    DateTime BatchCreatedAtUtc,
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
    /// S121 (T69) y S143: ruta del informe del lote cuando ya está escrito en la carpeta del lote —resuelta con la
    /// fecha de creación del lote—; nula si todavía no existe o si falta la carpeta de salida configurada. No
    /// escribe nada: es la consulta que evita volver a escribir un informe que ya está.
    /// </summary>
    string? FindExistingPath(string batchCode, DateTime batchCreatedAtUtc, string? outputFolder);

    /// <summary>Arma y, con carpeta de salida, escribe el informe del lote.</summary>
    NotificationReportResult Generate(NotificationReportRequest request);

    /// <summary>
    /// S145: arma las dos tablas del informe —notificados y no notificados— sin escribir ningún archivo, para que la
    /// corrida marque «arma las tablas» cuando de verdad están armadas y no antes. Un servicio que no separa los dos
    /// pasos responde con <see cref="Generate"/>.
    /// </summary>
    NotificationReport BuildTables(NotificationReportRequest request) => Generate(request).Report;

    /// <summary>
    /// S145: escribe el Excel del informe ya armado por <see cref="BuildTables"/>; sin carpeta de salida no escribe
    /// archivo. Un servicio que no separa los dos pasos responde con <see cref="Generate"/>.
    /// </summary>
    NotificationReportResult WriteReport(NotificationReportRequest request, NotificationReport report) =>
        Generate(request);
}
