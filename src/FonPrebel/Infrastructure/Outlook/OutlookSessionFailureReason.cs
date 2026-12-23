using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S168: el fallo de abrir Edge con el perfil propio de la aplicación viaja con un motivo corto, en
/// palabras del analista y sin arrastrar nada sensible —ni rutas del usuario, ni correos, ni detalle
/// técnico largo—. El detalle técnico completo queda en la bitácora de errores como la excepción interna.
/// </summary>
public sealed class OutlookEdgeLaunchFailure : PlaywrightException
{
    public OutlookEdgeLaunchFailure(string reason, Exception innerException)
        : base(reason, innerException)
    {
    }
}

/// <summary>
/// S168: clasifica por qué no se pudo abrir Edge con el perfil propio y devuelve el motivo corto y
/// accionable de la tarjeta. La evidencia manda: primero el mensaje del lanzamiento (Edge no instalado),
/// después los procesos vivos que usan el perfil (otra ventana de Edge), y sin nada de eso el motivo
/// general. Nunca inventa un motivo que no pueda probar y jamás devuelve rutas, correos ni texto técnico.
/// </summary>
public static class OutlookSessionFailureReason
{
    /// <summary>Motivo cuando hay otra ventana de Edge usando el perfil propio de la aplicación.</summary>
    public const string EdgeBusy = "Hay otra ventana de Edge usando el perfil de la aplicación.";

    /// <summary>Motivo cuando la máquina no tiene el Edge que la trampilla necesita.</summary>
    public const string EdgeMissing = "No se encontró Edge en este equipo.";

    /// <summary>Motivo general cuando Edge no se pudo abrir por otra causa.</summary>
    public const string ProfileUnopenable = "El perfil de Edge no se pudo abrir.";

    /// <summary>
    /// Devuelve el motivo corto de la tarjeta para el fallo de apertura. Nunca nulo: sin evidencia
    /// suficiente queda el motivo general, y la bitácora conserva la excepción original completa.
    /// </summary>
    public static string Describe(
        Exception exception,
        string profileDirectory,
        IOutlookEdgeProcessSource? processes = null)
    {
        ArgumentNullException.ThrowIfNull(exception);

        string message = exception.Message ?? string.Empty;

        if (LooksLikeMissingEdge(message))
        {
            return EdgeMissing;
        }

        if (IsProfileBusy(message, profileDirectory, processes))
        {
            return EdgeBusy;
        }

        return ProfileUnopenable;
    }

    private static bool LooksLikeMissingEdge(string message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return false;
        }

        bool namesEdge = message.Contains("msedge", StringComparison.OrdinalIgnoreCase)
            || message.Contains("edge", StringComparison.OrdinalIgnoreCase);

        return namesEdge
            && (message.Contains("not installed", StringComparison.OrdinalIgnoreCase)
                || message.Contains("doesn't exist", StringComparison.OrdinalIgnoreCase)
                || message.Contains("not found", StringComparison.OrdinalIgnoreCase)
                || message.Contains("Executable doesn't exist", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsProfileBusy(
        string message,
        string profileDirectory,
        IOutlookEdgeProcessSource? processes)
    {
        if (!string.IsNullOrEmpty(message)
            && (message.Contains("user data directory", StringComparison.OrdinalIgnoreCase)
                || message.Contains("user-data-dir", StringComparison.OrdinalIgnoreCase)
                || message.Contains("ProcessSingleton", StringComparison.OrdinalIgnoreCase))
            && (message.Contains("in use", StringComparison.OrdinalIgnoreCase)
                || message.Contains("already in use", StringComparison.OrdinalIgnoreCase)
                || message.Contains("being used", StringComparison.OrdinalIgnoreCase)
                || message.Contains("en uso", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(message) && message.Contains("appears to be in use", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return processes is not null
            && processes.ListEdgeProcesses().Any(
                process => OutlookProfileWindowCleaner.OwnsProfile(process.CommandLine, profileDirectory));
    }
}
