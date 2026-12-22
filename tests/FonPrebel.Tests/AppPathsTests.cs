using System.IO;
using FonPrebel.Infrastructure.FileStorage;

namespace FonPrebel.Tests;

/// <summary>
/// Fija el requisito S5: los datos locales viven en una raíz única con <c>Database</c>, <c>Logs</c> y
/// <c>Salida</c>, y las carpetas se crean al consultarlas, sin rutas absolutas quemadas.
/// </summary>
/// <remarks>
/// S159 (spec 0.57): la bitácora vive en la subcarpeta <c>Logs</c> de la raíz de las salidas —la carpeta
/// configurada o, sin ella, <c>Salida</c> local—, con las bitácoras del día en
/// <c>Logs\AAAA\MES EN LETRAS\DÍA</c> y las copias de lo vaciado en <c>Logs\Descartados\AAAA\MES EN
/// LETRAS\DÍA</c>; la carpeta <c>Logs</c> queda oculta. Los días ya escritos se siguen buscando en
/// <c>%LOCALAPPDATA%\FonPrebel\Logs\AAAA-MM-DD</c>.
/// </remarks>
public sealed class AppPathsTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Root_is_the_folder_received_by_the_constructor()
    {
        AppPaths paths = new(_temp.Path);

        Assert.Equal(Path.GetFullPath(_temp.Path), paths.Root);
        Assert.True(Directory.Exists(paths.Root), "La raíz de datos debe existir al construir las rutas.");
    }

    [Fact]
    public void The_three_subfolders_hang_from_the_root()
    {
        AppPaths paths = new(_temp.Path);

        Assert.Equal(Path.Combine(paths.Root, "Database"), paths.DatabaseDirectory);
        Assert.Equal(Path.Combine(paths.Root, "Salida"), paths.SalidaDirectory);

        // S159 (spec 0.57): sin carpeta de salida configurada, la bitácora va en <Salida>\Logs; la carpeta
        // <datos locales>\Logs es la raíz antigua, la de los días ya escritos.
        Assert.Equal(Path.Combine(paths.Root, "Salida", "Logs"), paths.LogsDirectory);
        Assert.Equal(Path.Combine(paths.Root, "Logs"), paths.LegacyLogsDirectory);
    }

    /// <summary>
    /// S159 (spec 0.57, regla 4): la carpeta del día tiene la misma estructura que el resto de las salidas, sin
    /// la carpeta del lote: año, mes en letras y día sin ceros (<c>Logs\2026\NOVIEMBRE\6</c>).
    /// </summary>
    [Theory]
    [InlineData(2026, 11, 6, "2026", "NOVIEMBRE", "6")]
    [InlineData(2026, 1, 5, "2026", "ENERO", "5")]
    [InlineData(2025, 12, 31, "2025", "DICIEMBRE", "31")]
    public void The_logs_folder_of_a_day_uses_the_year_month_name_day_format(
        int year,
        int month,
        int day,
        string yearFolder,
        string monthFolder,
        string dayFolder)
    {
        AppPaths paths = new(_temp.Path);
        DateOnly date = new(year, month, day);

        Assert.Equal(
            Path.Combine(paths.LogsDirectory, yearFolder, monthFolder, dayFolder),
            paths.LogsDayDirectory(date));
    }

    /// <summary>
    /// §2.29 (spec 0.30, regla 1): las tres bitácoras se llaman en español y los dos nombres anteriores siguen
    /// existiendo como nombres, porque son los de los días ya escritos.
    /// </summary>
    [Fact]
    public void The_log_file_names_are_exact()
    {
        AppPaths paths = new(_temp.Path);
        DateOnly date = new(2026, 11, 6);
        string folder = Path.Combine(paths.Root, "Salida", "Logs", "2026", "NOVIEMBRE", "6");
        string oldFolder = Path.Combine(paths.Root, "Logs", "2026-11-06");

        // S159 (spec 0.57, regla 4): los nombres vigentes van en la carpeta nueva del día.
        Assert.Equal(Path.Combine(folder, "ejecucion.log"), paths.ExecutionLogPath(date));
        Assert.Equal(Path.Combine(folder, "errores.log"), paths.ErrorLogPath(date));
        Assert.Equal(Path.Combine(folder, "inconsistencias.log"), paths.InconsistencyLogPath(date));
        Assert.Equal("ejecucion.log", Path.GetFileName(paths.ExecutionLogPath(date)));
        Assert.Equal("errores.log", Path.GetFileName(paths.ErrorLogPath(date)));
        Assert.Equal("inconsistencias.log", Path.GetFileName(paths.InconsistencyLogPath(date)));

        // Los días anteriores conservan su nombre en la carpeta antigua: se siguen nombrando igual, no se
        // renombran ni se mueven al consultarlos.
        Directory.CreateDirectory(oldFolder);
        string oldFile = Path.Combine(oldFolder, "execution.log");
        File.WriteAllLines(oldFile, ["ejecución del día anterior"]);

        Assert.Equal(Path.Combine(oldFolder, "execution.log"), paths.LegacyExecutionLogPath(date));
        Assert.Equal(Path.Combine(oldFolder, "errors.log"), paths.LegacyErrorLogPath(date));
        Assert.True(Directory.Exists(oldFolder), "La carpeta antigua del día sigue siendo la de antes.");
        Assert.Equal("ejecución del día anterior", File.ReadAllLines(oldFile).Single());
    }

    [Fact]
    public void Folders_are_created_when_they_are_queried()
    {
        AppPaths paths = new(_temp.Path);

        Assert.False(Directory.Exists(Path.Combine(paths.Root, "Database")));
        Assert.False(Directory.Exists(Path.Combine(paths.Root, "Logs")));
        Assert.False(Directory.Exists(Path.Combine(paths.Root, "Salida")));

        string database = paths.DatabaseDirectory;
        string logs = paths.LogsDayDirectory(new DateOnly(2026, 11, 6));
        string salida = paths.SalidaDirectory;

        Assert.True(Directory.Exists(database), "Database debe crearse al consultarla.");
        Assert.True(Directory.Exists(logs), "Logs\\AAAA\\MES\\DÍA debe crearse al consultarla.");
        Assert.True(Directory.Exists(salida), "Salida debe crearse al consultarla.");

        // S159 (regla 5): la raíz antigua de la bitácora no se crea; sólo se lee lo que ya está.
        Assert.False(
            Directory.Exists(Path.Combine(paths.Root, "Logs")),
            "La carpeta antigua de la bitácora no puede crearse al consultar la nueva.");
    }

    /// <summary>
    /// S159 (spec 0.57, reglas 4 y 7): la raíz de la bitácora es la subcarpeta <c>Logs</c> de la carpeta de salida
    /// configurada —la raíz de las salidas—, y sin carpeta configurada es la salida local.
    /// </summary>
    [Fact]
    public void The_logs_folder_hangs_inside_the_configured_output_root()
    {
        AppPaths paths = new(_temp.Path);
        string configured = Path.Combine(_temp.Path, "Pruebas");

        Assert.Equal(Path.Combine(paths.Root, "Salida", "Logs"), paths.LogsDirectory);

        paths.OutputFolderSource = () => configured;

        DateOnly date = new(2026, 12, 22);

        Assert.Equal(Path.Combine(configured, "Logs"), paths.LogsDirectory);
        Assert.False(
            Directory.Exists(configured),
            "Consultar la carpeta de la bitácora no crea la carpeta configurada.");

        Assert.Equal(
            Path.Combine(configured, "Logs", "2026", "DICIEMBRE", "22"),
            paths.LogsDayDirectory(date));
        Assert.Equal(
            Path.Combine(configured, "Logs", "2026", "DICIEMBRE", "22", "ejecucion.log"),
            paths.ExecutionLogPath(date));

        string dayFolder = paths.LogsDayDirectory(date);

        Assert.True(Directory.Exists(dayFolder), "La carpeta del día se crea al consultarla.");
    }

    /// <summary>
    /// S159 (spec 0.57, regla 4): la carpeta <c>Logs</c> la crea el sistema y queda oculta para que no se mezcle
    /// con los PDFs en el Explorador del analista.
    /// </summary>
    [Fact]
    public void The_logs_folder_is_created_and_left_hidden()
    {
        AppPaths paths = new(_temp.Path);
        string configured = Path.Combine(_temp.Path, "Pruebas");
        paths.OutputFolderSource = () => configured;

        string dayFolder = paths.LogsDayDirectory(new DateOnly(2026, 12, 22));

        Assert.True(Directory.Exists(paths.LogsDirectory), "La carpeta Logs debe crearla el sistema.");
        Assert.True(
            File.GetAttributes(paths.LogsDirectory).HasFlag(FileAttributes.Hidden),
            "La carpeta Logs tiene que quedar oculta para el analista.");
        Assert.Equal(Path.Combine(configured, "Logs", "2026", "DICIEMBRE", "22"), dayFolder);
        Assert.True(Directory.Exists(dayFolder));
    }

    /// <summary>
    /// S159 (spec 0.57, regla 4): las copias de las bitácoras vaciadas van en <c>Logs\Descartados</c>, al mismo nivel
    /// que la carpeta del año.
    /// </summary>
    [Fact]
    public void The_logs_backup_folder_hangs_inside_the_logs_folder()
    {
        AppPaths paths = new(_temp.Path);
        paths.OutputFolderSource = () => Path.Combine(_temp.Path, "Pruebas");

        DateOnly date = new(2026, 12, 22);

        Assert.Equal(
            Path.Combine(paths.LogsDirectory, "Descartados", "2026", "DICIEMBRE", "22"),
            paths.LogsBackupDirectory(date));
        Assert.True(Directory.Exists(paths.LogsBackupDirectory(date)));
        Assert.True(
            File.GetAttributes(paths.LogsDirectory).HasFlag(FileAttributes.Hidden),
            "La carpeta Logs sigue oculta al crear la de respaldos.");
    }

    [Fact]
    public void Already_existing_folders_are_reused()
    {
        AppPaths first = new(_temp.Path);
        string database = first.DatabaseDirectory;

        AppPaths second = new(_temp.Path);

        Assert.Equal(database, second.DatabaseDirectory);
        Assert.True(Directory.Exists(database));
    }

    [Fact]
    public void Empty_roots_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new AppPaths("   "));
    }
}
