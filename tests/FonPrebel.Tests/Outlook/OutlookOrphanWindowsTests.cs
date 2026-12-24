using System.IO;
using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S168 (T115): antes de abrir Edge, la aplicación cierra las ventanas huérfanas de una corrida anterior
/// que usen el perfil propio (el «no responde en 11 ms» del analista: Chromium no admite dos instancias
/// sobre la misma carpeta). La regla de seguridad es innegociable: sólo se cierra un proceso cuya línea
/// de comandos declara **exactamente** el perfil de la aplicación —el valor de su argumento
/// `user-data-dir`, comparado completo, no por fragmento—; jamás el Edge personal del analista ni una
/// ruta parecida. Las pruebas usan un doble de la fuente de procesos: ninguna abre Edge de verdad.
/// </summary>
public sealed class OutlookOrphanWindowsTests
{
    /// <summary>Perfil propio de la aplicación, con espacios en el nombre del usuario como en una máquina real.</summary>
    private const string Profile = @"C:\Users\Analista de Prueba\AppData\Local\FonPrebel\Edge\Outlook";

    /// <summary>Línea de comandos del Edge personal del analista: otro user-data-dir, nunca el de la app.</summary>
    private const string PersonalEdgeCommandLine =
        @"""C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"" --single-argument " +
        @"--user-data-dir=""C:\Users\Analista de Prueba\AppData\Local\Microsoft\Edge\User Data""";

    [Fact]
    public void S168_un_edge_ajeno_nunca_se_cierra()
    {
        FakeEdgeProcessSource source = new(
            new OutlookEdgeProcessSnapshot(100, PersonalEdgeCommandLine),
            new OutlookEdgeProcessSnapshot(101, @"msedge.exe --user-data-dir=""C:\Otra Carpeta\Perfil"""));
        OutlookProfileWindowCleaner cleaner = new(source);

        cleaner.CloseOrphanWindows(Profile);

        Assert.Empty(source.Closed);
        Assert.Empty(source.Killed);
    }

    [Fact]
    public void S168_las_ventanas_del_perfil_propio_se_cierran_primero_suave_y_luego_el_arreglo_sigue()
    {
        FakeEdgeProcessSource source = new(
            new OutlookEdgeProcessSnapshot(200,
                @"""C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"" " +
                $@"--user-data-dir=""{Profile}"" --no-first-run --no-default-browser-check"),
            new OutlookEdgeProcessSnapshot(201,
                $@"msedge.exe --type=renderer --user-data-dir=""{Profile}"""));
        OutlookProfileWindowCleaner cleaner = new(source);

        // «El arranque continúa»: la limpieza termina sin excepción y sólo tocó los procesos del perfil.
        cleaner.CloseOrphanWindows(Profile);

        Assert.Equal(new[] { 200, 201 }, source.Closed);
        Assert.Empty(source.Killed);
        // El cierre suave es el primero: se espera un plazo de gracia antes de forzar nada.
        Assert.Equal(OutlookProfileWindowCleaner.GracefulCloseWait, source.LastCloseWait);
    }

    [Fact]
    public void S168_una_ruta_parecida_nunca_se_confunde_con_el_perfil_propio()
    {
        FakeEdgeProcessSource source = new(
            new OutlookEdgeProcessSnapshot(300, $@"msedge.exe --user-data-dir=""{Profile} Extra"""),
            new OutlookEdgeProcessSnapshot(301, $@"msedge.exe --user-data-dir=""{Profile}2"""),
            new OutlookEdgeProcessSnapshot(302, @"msedge.exe --user-data-dir=""C:\Users\Analista de Prueba\AppData\Local\FonPrebel2\Edge\Outlook"""),
            new OutlookEdgeProcessSnapshot(303, $@"msedge.exe --user-data-dir=""{Profile} Backup"""),
            new OutlookEdgeProcessSnapshot(304, $@"msedge.exe --user-data-dir=""C:\Users\Analista de Prueba\AppData\Local\FonPrebel\Edge\Outlook"" --extension-process"));
        OutlookProfileWindowCleaner cleaner = new(source);

        // El 304 sí es del perfil propio: el argumento completo es exactamente la ruta.
        cleaner.CloseOrphanWindows(Profile);

        Assert.Equal(new[] { 304 }, source.Closed);
        Assert.Empty(source.Killed);
    }

    [Fact]
    public void S168_el_proceso_que_no_cierra_con_el_cierre_normal_se_fuerza_despues()
    {
        FakeEdgeProcessSource source = new(
            new OutlookEdgeProcessSnapshot(400, $@"msedge.exe --user-data-dir=""{Profile}"""))
        {
            OnClose = _ => false,
        };
        OutlookProfileWindowCleaner cleaner = new(source);

        cleaner.CloseOrphanWindows(Profile);

        // Primero se intentó el cierre suave y después, y sólo después, el forzado.
        Assert.Empty(source.Closed);
        Assert.Equal(new[] { 400 }, source.Killed);
    }

    [Fact]
    public void S168_un_proceso_sin_linea_de_comandos_nunca_se_cierra()
    {
        FakeEdgeProcessSource source = new(new OutlookEdgeProcessSnapshot(500, null));
        OutlookProfileWindowCleaner cleaner = new(source);

        cleaner.CloseOrphanWindows(Profile);

        Assert.Empty(source.Closed);
        Assert.Empty(source.Killed);
    }

    [Fact]
    public void S168_un_path_sin_comillas_y_con_espacios_no_da_lugar_al_cierre()
    {
        // Sin comillas una ruta con espacios no se puede leer con certeza: mejor no cerrar que cerrar de más.
        Assert.False(OutlookProfileWindowCleaner.OwnsProfile(
            @"msedge.exe --user-data-dir=C:\Users\Analista de Prueba\AppData\Local\FonPrebel\Edge\Outlook",
            Profile));
    }

    [Fact]
    public void S168_la_regla_de_dueno_compara_la_ruta_completa_con_tolerancia_de_barras_finales()
    {
        string commandLine = $@"msedge.exe --user-data-dir=""{Profile}\ """;

        Assert.True(OutlookProfileWindowCleaner.OwnsProfile(commandLine, Profile));
        Assert.True(OutlookProfileWindowCleaner.OwnsProfile(commandLine, Profile + @"\"));
        Assert.False(OutlookProfileWindowCleaner.OwnsProfile(commandLine, @"C:\Users\Otro\AppData\Local\FonPrebel\Edge\Outlook"));
    }

    /// <summary>
    /// El cierre de huérfanas vive antes del lanzamiento de Edge: así el arranque ya encuentra el perfil
    /// libre y el fallo real (si queda alguno) sale con su motivo accionable.
    /// </summary>
    /// <summary>
    /// S172 (T119): la ventana viva de la propia aplicación —la del reingreso y la espera del doble factor—
    /// no la cierra el limpiador. Los procesos de la instancia viva no se pueden identificar con certeza
    /// por fuera de Playwright (no hay un PID consultable del contexto vivo), así que con una instancia
    /// viva declarada el limpiador no cierra nada y lo registra; el Edge personal tampoco se toca nunca.
    /// </summary>
    [Fact]
    public void S172_con_la_instancia_viva_de_la_app_declarada_no_se_cierra_nada()
    {
        FakeEdgeProcessSource source = new(
            new OutlookEdgeProcessSnapshot(600, $@"msedge.exe --user-data-dir=\""{Profile}\"""),
            new OutlookEdgeProcessSnapshot(601, $@"msedge.exe --type=renderer --user-data-dir=\""{Profile}\"""),
            new OutlookEdgeProcessSnapshot(602, PersonalEdgeCommandLine));
        OutlookProfileWindowCleaner cleaner = new(source);

        cleaner.CloseOrphanWindows(Profile, appHasLiveBrowser: true);

        Assert.Empty(source.Closed);
        Assert.Empty(source.Killed);
    }

    [Fact]
    public void S168_antes_de_lanzar_edge_se_cerraran_las_huerfanas_del_perfil()
    {
        string source = ReadSource("src/Fonprebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs");

        int close = source.IndexOf("CloseOrphanEdgeWindows", StringComparison.Ordinal);
        int launch = source.IndexOf("LaunchPersistentContextAsync", StringComparison.Ordinal);

        Assert.True(close >= 0, "OpenAsync debe cerrar las ventanas huérfanas del perfil antes de lanzar Edge.");
        Assert.True(launch >= 0, "OpenAsync debe lanzar Edge con el perfil persistente.");
        Assert.True(
            close < launch,
            "El cierre de las ventanas huérfanas debe quedar antes del lanzamiento de Edge en OpenAsync.");
    }

    private static string ReadSource(string relativePath)
    {
        string root = FindRoot(AppContext.BaseDirectory);

        return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
    }

    private static string FindRoot(string start)
    {
        DirectoryInfo? directory = new(start);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FonPrebel.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);

        return directory!.FullName;
    }

    /// <summary>Doble de la fuente de procesos de Edge: lista lo que la prueba preparó y cuenta los cierres.</summary>
    private sealed class FakeEdgeProcessSource : IOutlookEdgeProcessSource
    {
        private readonly OutlookEdgeProcessSnapshot[] _processes;

        public FakeEdgeProcessSource(params OutlookEdgeProcessSnapshot[] processes) => _processes = processes;

        public List<int> Closed { get; } = [];

        public List<int> Killed { get; } = [];

        public TimeSpan? LastCloseWait { get; private set; }

        public Func<int, bool> OnClose { get; set; } = _ => true;

        public IReadOnlyList<OutlookEdgeProcessSnapshot> ListEdgeProcesses() => _processes;

        public bool TryCloseWindow(int processId, TimeSpan wait)
        {
            LastCloseWait = wait;

            if (!OnClose(processId))
            {
                return false;
            }

            Closed.Add(processId);

            return true;
        }

        public bool TryForceKill(int processId)
        {
            Killed.Add(processId);

            return true;
        }
    }
}
