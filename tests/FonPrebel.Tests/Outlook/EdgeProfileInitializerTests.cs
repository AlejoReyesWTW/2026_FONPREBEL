using System.IO;
using System.Text.Json;
using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S169 (T116, spec 0.63): la aplicación inicializa su propio perfil de Edge la primera vez que lo
/// necesita, de forma idempotente y segura: escribe sólo dentro del perfil de la aplicación los
/// archivos que evitan la importación de bienvenida del primer arranque (`Default/Preferences` y el
/// centinela `Default/First Run`), con escritura atómica; un perfil ya inicializado no se toca —ni
/// sus cookies, ni su historial, ni sus preferencias— y jamás se escribe fuera del perfil propio ni
/// se toca el registro de Windows ni políticas del sistema.
/// </summary>
public sealed class EdgeProfileInitializerTests : IDisposable
{
    private readonly TempDirectory _root = new();

    private string Profile => _root.Path;

    public void Dispose() => _root.Dispose();

    [Fact]
    public void S169_un_perfil_nuevo_se_prepara_con_las_banderas_de_primera_ejecucion()
    {
        bool seeded = EdgeProfileInitializer.Initialize(Profile);

        Assert.True(seeded);
        Assert.True(File.Exists(Path.Combine(Profile, "Default", "First Run")));
        string preferences = File.ReadAllText(Path.Combine(Profile, "Default", "Preferences"));

        using JsonDocument document = JsonDocument.Parse(preferences);

        Assert.Equal("Normal", document.RootElement.GetProperty("profile").GetProperty("exit_type").GetString());
        Assert.True(document.RootElement.GetProperty("profile").GetProperty("exited_cleanly").GetBoolean());
        Assert.True(document.RootElement.GetProperty("browser").GetProperty("has_seen_welcome_page").GetBoolean());
        Assert.True(document.RootElement.GetProperty("browser").GetProperty("has_seen_welcome_page_2").GetBoolean());
        Assert.False(document.RootElement.GetProperty("import").GetProperty("ask").GetBoolean());
    }

    [Fact]
    public void S169_un_perfil_ya_inicializado_no_se_toca()
    {
        EdgeProfileInitializer.Initialize(Profile);
        string preferencesPath = Path.Combine(Profile, "Default", "Preferences");
        File.WriteAllText(preferencesPath, "{\"profile\":{\"exit_type\":\"Crashed\"}}");
        DateTime before = File.GetLastWriteTimeUtc(preferencesPath);

        bool seeded = EdgeProfileInitializer.Initialize(Profile);

        Assert.False(seeded);
        Assert.Equal("{\"profile\":{\"exit_type\":\"Crashed\"}}", File.ReadAllText(preferencesPath));
        Assert.Equal(before, File.GetLastWriteTimeUtc(preferencesPath));
    }

    [Fact]
    public void S169_la_escritura_es_atomica_el_archivo_queda_legible_y_no_quedan_temporales()
    {
        EdgeProfileInitializer.Initialize(Profile);

        // El Preferences queda como un documento JSON legible por Edge y no queda ningún archivo
        // temporal a medio escribir dentro del perfil.
        using JsonDocument _ = JsonDocument.Parse(File.ReadAllText(Path.Combine(Profile, "Default", "Preferences")));
        string[] files = Directory.GetFiles(Path.Combine(Profile, "Default"), "*", SearchOption.AllDirectories);

        Assert.Equal(
            new[] { "First Run", "Preferences" },
            files.Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void S169_las_cookies_y_los_datos_del_perfil_nunca_se_tocan()
    {
        Directory.CreateDirectory(Path.Combine(Profile, "Default"));
        string cookiesPath = Path.Combine(Profile, "Default", "Cookies");
        File.WriteAllText(cookiesPath, "datos-de-sesion-de-la-app");

        EdgeProfileInitializer.Initialize(Profile);

        Assert.Equal("datos-de-sesion-de-la-app", File.ReadAllText(cookiesPath));
    }

    [Fact]
    public void S169_inicializar_es_idempotente_y_segundo_pase_no_escribe()
    {
        Assert.True(EdgeProfileInitializer.Initialize(Profile));
        string preferencesPath = Path.Combine(Profile, "Default", "Preferences");
        DateTime before = File.GetLastWriteTimeUtc(preferencesPath);

        Assert.False(EdgeProfileInitializer.Initialize(Profile));
        Assert.Equal(before, File.GetLastWriteTimeUtc(preferencesPath));
    }

    [Fact]
    public void S169_un_fallo_al_escribir_no_rompe_el_flujo()
    {
        // Un directorio que no se puede reemplazar por un archivo: la inicialización avisa (falso)
        // en vez de lanzar; el arranque sigue su camino.
        Directory.CreateDirectory(Profile);
        File.WriteAllText(Path.Combine(Profile, "Default"), "no-es-un-directorio");

        Assert.False(EdgeProfileInitializer.Initialize(Profile));
    }

    /// <summary>
    /// La pre-semilla vive antes del lanzamiento de Edge en OpenAsync: así el primer arranque ya
    /// encuentra el perfil inicializado y la importación de bienvenida (exitCode 21) no aparece.
    /// </summary>
    [Fact]
    public void S169_antes_de_lanzar_edge_se_inicializa_el_perfil_propio()
    {
        string source = ReadSource("src/Fonprebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs");

        int seed = source.IndexOf("EdgeProfileInitializer.Initialize", StringComparison.Ordinal);
        int orphanClose = source.IndexOf("CloseOrphanEdgeWindows", StringComparison.Ordinal);
        int launch = source.IndexOf("LaunchPersistentContextAsync", StringComparison.Ordinal);

        Assert.True(seed >= 0, "OpenAsync debe inicializar el perfil propio antes de lanzar Edge.");
        Assert.True(orphanClose >= 0, "OpenAsync debe cerrar las ventanas huérfanas antes de lanzar Edge.");
        Assert.True(
            seed < orphanClose && orphanClose < launch,
            "La inicialización del perfil debe quedar antes del cierre de huérfanas y del lanzamiento.");
    }

    private static string ReadSource(string relativePath)
    {
        string root = FindRoot(AppContext.BaseDirectory);

        return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
    }

    private static string FindRoot(string start)
    {
        DirectoryInfo? current = new(start);

        while (current is not null && !File.Exists(Path.Combine(current.FullName, "FonPrebel.sln")))
        {
            current = current.Parent;
        }

        return current?.FullName ?? start;
    }
}
