namespace FonPrebel.Presentation.Navigation;

/// <summary>
/// Registro único de las secciones de navegación. La UI se construye a partir de esta lista,
/// de modo que el orden y los títulos no puedan desincronizarse entre la vista y el modelo.
/// </summary>
public static class SectionCatalog
{
    /// <summary>Sección que se abre al iniciar la aplicación.</summary>
    public const string DefaultSectionKey = "execution";

    /// <summary>
    /// Las secciones del menú, en el orden obligatorio del spec. S141: «Inicio de sesión» ya no es una de
    /// ellas —en esta versión no va—; su ViewModel y su vista siguen en el código por si otra versión decide
    /// activarlos. El pie de la barra lateral muestra ahí mismo el nombre y la versión de la aplicación.
    /// </summary>
    public static IReadOnlyList<SectionDefinition> Sections { get; } = new SectionDefinition[]
    {
        new("execution", "Ejecución", Wpf.Ui.Controls.SymbolRegular.Play24),
        new("history", "Historial y reportes", Wpf.Ui.Controls.SymbolRegular.History24),
        new("logs", "Logs", Wpf.Ui.Controls.SymbolRegular.DocumentText24),
        new("settings", "Configuración", Wpf.Ui.Controls.SymbolRegular.Settings24),
        new("metrics", "Métricas", Wpf.Ui.Controls.SymbolRegular.DataBarVertical24),
        new("connections", "Conexiones", Wpf.Ui.Controls.SymbolRegular.PlugConnected24),
    };

    /// <summary>
    /// Las secciones que van al pie de la barra lateral, separadas del resto. Hoy no hay ninguna: al retirar
    /// «Inicio de sesión» (S141) el pie quedó para el nombre y la versión de la aplicación.
    /// </summary>
    public static IReadOnlyList<string> FooterSectionKeys { get; } = Array.Empty<string>();
}
