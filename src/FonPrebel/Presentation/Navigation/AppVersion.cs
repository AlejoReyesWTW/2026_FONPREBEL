namespace FonPrebel.Presentation.Navigation;

/// <summary>
/// S141: nombre y versión visibles de la aplicación. La versión se lee del ensamblado —nunca se escribe a
/// mano— para que cambiar <c>&lt;Version&gt;</c> en el proyecto cambie solo lo que se ve en pantalla.
/// </summary>
public static class AppVersion
{
    /// <summary>Nombre de la aplicación tal como se muestra en el pie de la barra lateral.</summary>
    public const string AppName = "Fon Prebel";

    /// <summary>Versión del ensamblado de la aplicación en formato «mayor.menor.parche».</summary>
    public static string Current => Format(typeof(AppVersion).Assembly.GetName().Version);

    /// <summary>Texto visible del pie de la barra lateral: el nombre y la versión.</summary>
    public static string Label => $"{AppName} {Current}";

    /// <summary>
    /// Formatea una versión como «mayor.menor.parche»; la revisión se agrega sólo cuando no es cero.
    /// Una versión ausente se muestra como «0.0.0», nunca vacía.
    /// </summary>
    public static string Format(Version? version)
    {
        if (version is null)
        {
            return "0.0.0";
        }

        int major = Math.Max(version.Major, 0);
        int minor = Math.Max(version.Minor, 0);
        int build = Math.Max(version.Build, 0);
        int revision = Math.Max(version.Revision, 0);

        return revision == 0
            ? $"{major}.{minor}.{build}"
            : $"{major}.{minor}.{build}.{revision}";
    }
}
