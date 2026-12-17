using FonPrebel.Application.Services;

namespace FonPrebel.Application.Interfaces;

/// <summary>Escritor del Excel del informe de notificaciones de la fase 5 (T67, S119).</summary>
public interface INotificationReportWriter
{
    /// <summary>Escribe el informe en <paramref name="path"/> en un solo paso.</summary>
    void Write(string path, NotificationReport report);
}
