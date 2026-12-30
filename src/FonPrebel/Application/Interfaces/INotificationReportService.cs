using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Pedido del informe de notificaciones de un lote (T67, S119; T79; S143; S158). El momento de generación es
/// opcional: el pedido que no lo trae produce el informe con la hora en que se arma (S128). El informe son las dos
/// tablas del lote y nada más: no lleva bloque de fases.
/// </summary>
/// <param name="BatchCode">Código del lote: nombra el archivo y la carpeta.</param>
/// <param name="PeriodYear">Año del período que se escribe en el informe.</param>
/// <param name="PeriodMonth">Mes del período que se escribe en el informe.</param>
/// <param name="ReportsFolder">
/// Ruta de reportes efectiva (S163): la configurada por el analista o la subcarpeta «Reportes» de la raíz de salida,
/// resuelta por <see cref="BatchFolderResolver.ReportsRoot"/>. Ahí se escribe
/// <c>&lt;ruta&gt;\AAAA\MES\DÍA\CÓDIGO\Informe de notificaciones CÓDIGO.xlsx</c>. Nula deja el informe sin archivo
/// y con su motivo: la aplicación nunca falla en silencio.
/// </param>
/// <param name="Recipients">Personas del lote con su estado de envío.</param>
/// <param name="BatchCreatedAtUtc">
/// Fecha de creación del lote en UTC: con ella, y no con la hora en que se escribe, se resuelve la carpeta del
/// lote —año, mes en letras y día de la ejecución (S143).
/// </param>
/// <param name="GeneratedAt">Momento del informe; nulo usa la hora del equipo.</param>
/// <param name="Duration">S182 (T130): lo que tardó el lote; nulo lo muestra como «—».</param>
public sealed record NotificationReportRequest(
    string BatchCode,
    int PeriodYear,
    int PeriodMonth,
    string? ReportsFolder,
    IReadOnlyList<BatchRecipient> Recipients,
    DateTime BatchCreatedAtUtc,
    DateTime? GeneratedAt = null,
    string? SenderAccount = null,
    TimeSpan? Duration = null);

/// <summary>
/// Resultado de generar el informe: datos, nombre y ruta cuando se escribió. S158: cuando no se escribió archivo,
/// <see cref="Reason"/> dice por qué, para que la aplicación lo avise en vez de callarse.
/// </summary>
public sealed record NotificationReportResult(
    NotificationReport Report,
    string FileName,
    string? Path,
    bool Written,
    string? Reason = null);

/// <summary>Servicio de aplicación del informe de notificaciones de la fase 5 (T67, S119; S158).</summary>
public interface INotificationReportService
{
    /// <summary>Nombre exacto del archivo del informe para el lote.</summary>
    string FileName(string batchCode);

    /// <summary>
    /// S121 (T69), S143 y S158: ruta del informe del lote cuando ya está escrito en la ruta de informes —resuelta
    /// con la fecha de creación del lote—; nula si todavía no existe o si falta la ruta de informes configurada.
    /// No escribe nada: es la consulta que decide si el informe del lote está listo.
    /// </summary>
    string? FindExistingPath(string batchCode, DateTime batchCreatedAtUtc, string? reportsFolder);

    /// <summary>Arma y, con ruta de informes, escribe el informe del lote.</summary>
    NotificationReportResult Generate(NotificationReportRequest request);

    /// <summary>
    /// S145: arma las dos tablas del informe —notificados y no notificados— sin escribir ningún archivo, para que la
    /// corrida marque «arma las tablas» cuando de verdad están armadas y no antes. Un servicio que no separa los dos
    /// pasos responde con <see cref="Generate"/>.
    /// </summary>
    NotificationReport BuildTables(NotificationReportRequest request) => Generate(request).Report;

    /// <summary>
    /// S145: escribe el Excel del informe ya armado por <see cref="BuildTables"/>; sin ruta de informes no escribe
    /// archivo y lo dice en <see cref="NotificationReportResult.Reason"/>. Un servicio que no separa los dos pasos
    /// responde con <see cref="Generate"/>.
    /// </summary>
    NotificationReportResult WriteReport(NotificationReportRequest request, NotificationReport report) =>
        Generate(request);
}
