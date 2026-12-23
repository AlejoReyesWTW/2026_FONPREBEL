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
}
