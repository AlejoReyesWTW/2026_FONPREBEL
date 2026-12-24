using System.IO;
using System.Text.Json;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S169 (T116, spec 0.63): la aplicación inicializa su propio perfil de Edge la primera vez que lo
/// necesita, por sí sola y sin pedirle nada al analista. Escribe, sólo dentro del perfil de la
/// aplicación, los archivos que evitan la importación de bienvenida del primer arranque (el
/// <c>exitCode=21</c> que moría al instante en headless): <c>Default/Preferences</c> con las banderas
/// de primera ejecución ya vistas y el centinela <c>Default/First Run</c>. Las reglas son
/// innegociables: un perfil ya inicializado no se toca (ni sus cookies, ni su historial, ni sus
/// preferencias), la escritura es atómica (archivo temporal y reemplazo, nunca un
/// <c>Preferences</c> corrupto), es idempotente y jamás toca el Edge personal del analista, el
/// registro de Windows ni políticas del sistema. Best-effort: si el sistema no permite escribir, la
/// inicialización avisa (falso) y el flujo sigue su camino.
/// </summary>
public static class EdgeProfileInitializer
{
    /// <summary>Subcarpeta de perfil por omisión de Chromium dentro del perfil propio.</summary>
    private const string DefaultFolder = "Default";

    /// <summary>Centinela de primera ejecución de Chromium.</summary>
    private const string FirstRunSentinel = "First Run";

    /// <summary>Preferencias de Chromium.</summary>
    private const string PreferencesFile = "Preferences";

    /// <summary>S176: cuántas veces se intenta borrar el perfil cuando Edge tarda en soltar sus archivos.</summary>
    private const int ResetAttempts = 3;

    /// <summary>S176: pausa entre los intentos de borrado del perfil.</summary>
    private static readonly TimeSpan ResetRetryDelay = TimeSpan.FromMilliseconds(750);

    /// <summary>
    /// S176: motivo corto y seguro cuando el perfil propio no se pudo borrar, sin rutas del usuario; es
    /// el que puede llegar a la tarjeta (§2.30 r33). El detalle técnico queda en la excepción interna.
    /// </summary>
    public const string ResetFailureReason =
        "No se pudo borrar el perfil propio de Edge de la aplicación para descartar la sesión de Outlook; hay archivos del perfil ocupados y la sesión no se descartó.";

    /// <summary>
    /// Prepara el perfil propio para su primer arranque. Devuelve verdadero sólo cuando escribió la
    /// pre-semilla; falso si el perfil ya estaba inicializado o si el sistema no lo permitió. Nunca
    /// lanza: un fallo aquí no puede detener la comprobación de la sesión.
    /// </summary>
    public static bool Initialize(string profileDirectory)
    {
        if (string.IsNullOrWhiteSpace(profileDirectory))
        {
            return false;
        }

        try
        {
            string defaultFolder = Path.Combine(profileDirectory, DefaultFolder);
            string preferencesPath = Path.Combine(defaultFolder, PreferencesFile);
            string firstRunPath = Path.Combine(defaultFolder, FirstRunSentinel);

            // Un perfil con datos (preferencias, centinela o cookies) ya vive: no se pisa nada.
            // Sin la carpeta Default todavía no hay perfil: la pre-semilla procede.
            if (Directory.Exists(defaultFolder)
                && (File.Exists(preferencesPath)
                    || File.Exists(firstRunPath)
                    || Directory.EnumerateFiles(defaultFolder, "*", SearchOption.TopDirectoryOnly).Any()))
            {
                return false;
            }

            string preferences = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["profile"] = new Dictionary<string, object>
                {
                    ["exit_type"] = "Normal",
                    ["exited_cleanly"] = true,
                },
                ["browser"] = new Dictionary<string, object>
                {
                    ["has_seen_welcome_page"] = true,
                    ["has_seen_welcome_page_2"] = true,
                },
                ["import"] = new Dictionary<string, object>
                {
                    ["ask"] = false,
                },
            });

            // Escritura atómica: temporal primero, reemplazo después; nunca un Preferences a medias.
            Directory.CreateDirectory(defaultFolder);
            WriteAtomically(preferencesPath, preferences);

            // El centinela de primera ejecución: su sola existencia cuenta para Chromium.
            using (File.Create(firstRunPath))
            {
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or System.Security.SecurityException
            or NotSupportedException
            or ArgumentException)
        {
            Serilog.Log.Logger.Warning(
                exception,
                "No se pudo preparar el perfil propio de Edge para su primer arranque; el arranque continúa sin la pre-semilla.");

            return false;
        }
    }

    /// <summary>Escribe el archivo por su temporal y lo reemplaza, dentro de la misma carpeta.</summary>
    private static void WriteAtomically(string path, string content)
    {
        string temporary = path + ".fnpb-tmp";

        File.WriteAllText(temporary, content);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>
    /// S176 (spec 0.69): borra <b>exactamente</b> la carpeta del perfil propio de la aplicación —con sus
    /// cookies, su <c>Local State</c>, sus <c>Login Data</c> y todo lo demás, porque el perfil de Edge
    /// está firmado con una cuenta Microsoft y esa sesión del navegador vuelve a autenticar Outlook por
    /// SSO después de limpiar sólo cookies— y la vuelve a crear con la pre-semilla (S169). Las reglas
    /// son innegociables: sólo se borra la carpeta cuyo camino llega exacto —nunca el Edge personal del
    /// analista, jamás una carpeta parecida (<c>Outlook2</c>, <c>Outlook_Bak</c>) y jamás una raíz de
    /// disco—; el borrado es tolerante a archivos que Edge tarda en soltar (reintenta unos instantes);
    /// y si aun así no se puede borrar, <b>el descarte no se finge</b>: lanza <see
    /// cref="OutlookProfileResetException"/> con el motivo corto y seguro de <see
    /// cref="ResetFailureReason"/> —el detalle técnico queda en su excepción interna— y el flujo de la
    /// sesión se detiene en vez de seguir con el perfil viejo a medias.
    /// </summary>
    public static async Task ResetForDiscardAsync(string profileDirectory)
    {
        if (string.IsNullOrWhiteSpace(profileDirectory))
        {
            throw new ArgumentException("El perfil de Edge no puede estar vacío.", nameof(profileDirectory));
        }

        string fullPath = Path.GetFullPath(profileDirectory);

        if (IsFileSystemRoot(fullPath))
        {
            throw new OutlookProfileResetException(
                "No se pudo borrar el perfil propio de Edge de la aplicación para descartar la sesión: la carpeta indicada no puede ser una raíz de disco.",
                new ArgumentException("La carpeta del perfil propio no puede ser una raíz de disco.", nameof(profileDirectory)));
        }

        Exception? lastFailure = null;

        for (int attempt = 1; attempt <= ResetAttempts; attempt++)
        {
            try
            {
                if (Directory.Exists(fullPath))
                {
                    Directory.Delete(fullPath, recursive: true);
                }

                // La carpeta vuelve a existir, vacía y con la pre-semilla de siempre (S169): el siguiente
                // arranque de Edge no muestra su pantalla de bienvenida ni importación.
                Directory.CreateDirectory(fullPath);
                Initialize(fullPath);

                return;
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or System.Security.SecurityException)
            {
                lastFailure = exception;

                if (attempt < ResetAttempts)
                {
                    await Task.Delay(ResetRetryDelay).ConfigureAwait(false);
                }
            }
        }

        throw new OutlookProfileResetException(
            ResetFailureReason,
            lastFailure ?? new InvalidOperationException("No se pudo borrar la carpeta del perfil propio de Edge."));
    }

    /// <summary>S176: una raíz de disco («C:\», «\\servidor\share») jamás puede ser un perfil que se borre.</summary>
    private static bool IsFileSystemRoot(string fullPath)
    {
        string root = Path.GetPathRoot(fullPath) ?? string.Empty;

        return string.Equals(
            fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// S176 (spec 0.69): el descarte de la sesión no pudo borrar el perfil propio de Edge de la aplicación —
/// Edge tardó en soltar sus archivos o el sistema no dejó borrar—. El motivo público es corto y seguro,
/// sin rutas del usuario: es el que puede llegar a la tarjeta; el detalle técnico real queda en la
/// excepción interna, para la bitácora de errores (§2.29 r3).
/// </summary>
public sealed class OutlookProfileResetException : Exception
{
    public OutlookProfileResetException(string reason, Exception innerException)
        : base(reason, innerException)
    {
    }
}
