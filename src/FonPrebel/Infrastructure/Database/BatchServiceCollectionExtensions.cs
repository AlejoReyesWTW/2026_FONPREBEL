using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Infrastructure.FileStorage;
using Microsoft.Extensions.DependencyInjection;

namespace FonPrebel.Infrastructure.Database;

/// <summary>
/// Registro de lotes, ejecuciones y destinatarios (S8, S20): los almacenes de persistencia y los servicios
/// de aplicación que los gobiernan.
/// </summary>
/// <remarks>
/// Todos son sin estado entre operaciones —cada llamada abre su propio contexto de base— y viven como
/// singletons del host, igual que el resto de la infraestructura.
/// </remarks>
public static class BatchServiceCollectionExtensions
{
    /// <summary>Registra el ciclo de vida de lotes, la reanudación con huellas y las reglas de no duplicación.</summary>
    public static IServiceCollection AddFonPrebelBatches(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IBatchCodeGenerator, BatchCodeGenerator>();
        services.AddSingleton<IBatchStore, BatchStore>();
        services.AddSingleton<IBatchStateQuery, BatchStateQuery>();

        // §2.31: la consulta de sólo lectura de la sección Historial. No escribe: lee lotes, personas y conteos.
        services.AddSingleton<IBatchHistoryQuery, BatchHistoryQuery>();
        services.AddSingleton<IBatchRecipientStore, BatchRecipientStore>();
        services.AddSingleton<IInputFingerprintStore, InputFingerprintStore>();
        services.AddSingleton<IPhaseExecutionStore, PhaseExecutionStore>();
        services.AddSingleton<IFileFingerprintReader, FileFingerprintReader>();

        services.AddSingleton<RecipientProcessingPolicy>();

        services.AddSingleton<IBatchService, BatchService>();
        services.AddSingleton<IBatchRecipientService, BatchRecipientService>();
        services.AddSingleton<IInputFingerprintService, InputFingerprintService>();
        services.AddSingleton<IBatchResumeService, BatchResumeService>();
        services.AddSingleton<IPhaseExecutionService, PhaseExecutionService>();

        // T67/S119: la fase 5 arma el informe de notificaciones y lo escribe con OpenXml en la subcarpeta del lote.
        services.AddSingleton<INotificationReportWriter, NotificationReportWorkbookWriter>();
        services.AddSingleton<INotificationReportService, NotificationReportService>();

        // S121: el abridor de carpetas del «Historial y reportes» (el botón de Excel abre la carpeta del
        // informe del lote). Va registrado como el resto de la infraestructura para poder sustituirlo.
        services.AddSingleton<IFolderOpener, FolderOpener>();

        // T3 y Anexo F.7: las corridas vivas de esta sesión y la detección de la que quedó en EJECUTANDO sin
        // ningún proceso que la esté haciendo.
        services.AddSingleton<ILiveRunRegistry, LiveRunRegistry>();
        services.AddSingleton<IInterruptedExecutionService, InterruptedExecutionService>();

        // §2.28 regla 9: cancelar no borra, mueve y restaura. El descarte de la corrida cancelada vive en su
        // propio servicio porque no es persistencia: mueve archivos, marca destinatarios y devuelve la PLANILLA.
        services.AddSingleton<IBatchDiscardService, BatchDiscardService>();

        return services;
    }
}
