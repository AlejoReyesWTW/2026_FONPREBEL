using FonPrebel.Application.Interfaces;
using Serilog;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// S166 (spec 0.61): el reingreso con la cuenta configurada desde la pantalla Conexiones. La tarjeta del
/// correo ofrece el botón «Iniciar sesión de nuevo con la cuenta configurada», que descarta la sesión guardada
/// en el perfil propio de la aplicación y vuelve a entrar con la cuenta configurada —la misma vía de la
/// comprobación de sesión, no un segundo mecanismo— y después vuelve a comprobar la conexión para que el
/// resultado quede en el mini-log de la tarjeta.
/// </summary>
public sealed partial class ConnectionsViewModel
{
    /// <summary>Destino del correo en el monitor; es la única tarjeta que ofrece el reingreso.</summary>
    private const string EmailTargetKey = "email";

    private readonly IOutlookSessionRenewal? _sessionRenewal;

    /// <summary>
    /// Renueva la sesión del correo y deja el resultado a la vista: la tarjeta vuelve a comprobar la conexión,
    /// de modo que el mini-log dice si la sesión quedó activa con la cuenta configurada o si sigue sin entrar.
    /// S168: el reingreso no falla en silencio —un resultado que no quedó activo deja su motivo en la
    /// bitácora, y la comprobación que sigue lleva el fallo real (con su motivo accionable) al mini-log.
    /// </summary>
    private async Task RenewEmailSessionAsync()
    {
        if (_sessionRenewal is null)
        {
            return;
        }

        try
        {
            OutlookSessionResult renewal = await _sessionRenewal.RenewAsync().ConfigureAwait(true);

            // S174 (spec 0.67): el resultado del reingreso —y, cuando la pantalla quedó sin reconocer, qué
            // se vio en la ventana— queda en el mini-log de la tarjeta, corto y sin datos sensibles.
            if (_targetsByKey.TryGetValue(EmailTargetKey, out ConnectionTargetViewModel? emailCard))
            {
                emailCard.ReportAdvisory("Reingreso: " + renewal.Message);
            }

            if (!renewal.SessionActive)
            {
                Log.Warning("Reingreso de la sesión de Outlook: {Motivo:l}", renewal.Message);
            }
        }
        finally
        {
            try
            {
                await _monitor.CheckNowAsync(EmailTargetKey).ConfigureAwait(true);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException && exception is not OperationCanceledException)
            {
                // La comprobación traduce sus propios fallos a un resultado; acá sólo se protege la interfaz.
                Log.Warning(exception, "Conexiones: no se pudo volver a comprobar el correo después de renovar la sesión.");
            }
        }
    }
}
