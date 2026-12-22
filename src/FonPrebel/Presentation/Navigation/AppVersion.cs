namespace FonPrebel.Presentation.Navigation;

/// <summary>
/// S141: la versión visible de la aplicación en el pie de la barra lateral. La versión se lee del ensamblado —nunca
/// se escribe a mano— para que cambiar <c>&lt;Version&gt;</c> en el proyecto cambie solo lo que se ve en pantalla.
/// </summary>
public static class AppVersion
{
    /// <summary>Palabra que precede al número de versión en el pie de la barra lateral.</summary>
    public const string VersionLabel = "Versión";

    /// <summary>Versión del ensamblado de la aplicación en formato «mayor.menor.parche».</summary>
    public static string Current => Format(typeof(AppVersion).Assembly.GetName().Version);

    /// <summary>
    /// Texto visible del pie de la barra lateral: «Versión 0.1.0». Sólo el número de versión, porque el
    /// nombre de la aplicación ya se sabe y ocupa espacio de más en ese rincón.
    /// </summary>
    public static string Label => $"{VersionLabel} {Current}";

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
