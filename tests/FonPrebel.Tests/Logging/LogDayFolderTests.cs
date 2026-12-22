using System.Globalization;
using System.IO;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using Serilog;
using Serilog.Core;
using Xunit;

namespace FonPrebel.Tests.Logging;

/// <summary>
/// S159 (spec 0.57, regla 4): las bitácoras viven en la subcarpeta <c>Logs</c> de la raíz de las salidas y usan la
/// misma estructura de carpetas que el resto, sin la carpeta del lote: <c>Logs\AAAA\MES EN LETRAS\DÍA\</c>, con
/// la carpeta del día creada sola al escribir.
/// </summary>
/// <remarks>
/// Las rutas esperadas se arman acá con literales —no con la API que se está probando— para que la prueba diga
/// de verdad dónde tiene que quedar el archivo. Todo se afirma sobre los archivos reales de un directorio
/// temporal, escritos con la bitácora de la aplicación y leídos con el mismo lector de la pantalla Logs.
/// </remarks>
[Collection(LogCollection.Name)]
public sealed class LogDayFolderTests : IDisposable
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// La carpeta nueva del día sin carpeta de salida configurada: la salida local de la aplicación,
    /// <c>Salida\Logs\AAAA\MES EN LETRAS\DÍA</c>, con el día sin ceros.
    /// </summary>
    private static string NewDayFolder(string root, DateOnly day) =>
        Path.Combine(
            root,
            "Salida",
            "Logs",
            day.Year.ToString("0000", CultureInfo.InvariantCulture),
            BatchFolderResolver.MonthFolder(day.Month),
            day.Day.ToString(CultureInfo.InvariantCulture));

    /// <summary>La carpeta antigua del día: <c>Logs\AAAA-MM-DD</c> bajo los datos locales, la de los días ya escritos.</summary>
    private static string OldDayFolder(string root, DateOnly day) =>
        Path.Combine(root, "Logs", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    /// <summary>
    /// S159 (regla 4): al escribir, el archivo queda en <c>Logs\AAAA\MES EN LETRAS\DÍA\</c> y la carpeta del día
    /// se crea sola; el día nuevo no se escribe en la carpeta antigua. Sin carpeta de salida configurada, la raíz es
    /// la salida local de la aplicación.
    /// </summary>
    [Fact]
    public void Writing_a_log_creates_the_day_folder_in_the_new_structure()
    {
        AppPaths paths = new(_temp.Path);
        string expected = NewDayFolder(_temp.Path, Today);

        Assert.False(Directory.Exists(expected), "La carpeta del día no puede existir antes de escribir.");

        using (Logger logger = FonPrebelLogging.CreateConfiguration(paths, out _).CreateLogger())
        {
            logger.Information("mensaje del día");
            logger.Error("error del día");
            InconsistencyLog.Write(logger, "incongruencia del día");
        }

        Assert.True(Directory.Exists(expected), $"La carpeta del día debe crearse sola en '{expected}'.");
        Assert.True(File.Exists(Path.Combine(expected, "ejecucion.log")), "Falta ejecucion.log en la carpeta nueva.");
        Assert.True(File.Exists(Path.Combine(expected, "errores.log")), "Falta errores.log en la carpeta nueva.");
        Assert.True(
            File.Exists(Path.Combine(expected, "inconsistencias.log")),
            "Falta inconsistencias.log en la carpeta nueva.");
        Assert.False(
            Directory.Exists(OldDayFolder(_temp.Path, Today)),
            "El día nuevo no puede escribirse en la carpeta antigua.");
    }

    /// <summary>
    /// S159 (reglas 4 y 7): con carpeta de salida configurada, la bitácora va en su subcarpeta <c>Logs</c> —al lado
    /// de los PDFs, los respaldos y los descartados— y no en la salida local.
    /// </summary>
    [Fact]
    public void Writing_a_log_uses_the_logs_folder_inside_the_configured_output_root()
    {
        AppPaths paths = new(_temp.Path);
        string configuredRoot = Path.Combine(_temp.Path, "Pruebas");
        paths.OutputFolderSource = () => configuredRoot;

        string expected = Path.Combine(
            configuredRoot,
            "Logs",
            Today.Year.ToString("0000", CultureInfo.InvariantCulture),
            BatchFolderResolver.MonthFolder(Today.Month),
            Today.Day.ToString(CultureInfo.InvariantCulture));

        using (Logger logger = FonPrebelLogging.CreateConfiguration(paths, out _).CreateLogger())
        {
            logger.Information("mensaje del día con carpeta configurada");
            logger.Error("error del día con carpeta configurada");
            InconsistencyLog.Write(logger, "incongruencia con carpeta configurada");
        }

        Assert.True(Directory.Exists(expected), $"La carpeta del día debe existir en '{expected}'.");
        Assert.True(File.Exists(Path.Combine(expected, "ejecucion.log")));
        Assert.True(File.Exists(Path.Combine(expected, "errores.log")));
        Assert.True(File.Exists(Path.Combine(expected, "inconsistencias.log")));
        Assert.False(
            Directory.Exists(Path.Combine(_temp.Path, "Salida", "Logs")),
            "Con carpeta configurada, la bitácora no se escribe en la salida local.");
    }

    /// <summary>
    /// Regla 1: el día con bitácoras en la estructura nueva se lee de la estructura nueva.
    /// </summary>
    [Fact]
    public void The_day_logs_are_found_in_the_new_day_folder()
    {
        AppPaths paths = new(_temp.Path);
        DateOnly day = new(2026, 12, 22);
        string folder = NewDayFolder(_temp.Path, day);
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "ejecucion.log");
        File.WriteAllLines(file, ["ejecución del 22 de diciembre"]);

        LogFileLocation location = LogFileCatalog.Execution(paths, day);

        Assert.Equal(file, location.Path);
        Assert.Equal("ejecucion.log", location.Name);
        Assert.Single(LogFileReader.ReadLastLines(location.Path, 10));
        Assert.All(
            LogFileCatalog.All(paths, day),
            dayFile => Assert.Equal(folder, Path.GetDirectoryName(dayFile.Path)));
    }

    /// <summary>
    /// Regla 2: el día que no tiene nada en la estructura nueva se sigue leyendo de la carpeta antigua
    /// (<c>Logs\AAAA-MM-DD\</c>), sin mover ni renombrar nada de lo que ya estaba escrito.
    /// </summary>
    [Fact]
    public void A_day_without_logs_in_the_new_structure_is_read_from_the_old_day_folder()
    {
        AppPaths paths = new(_temp.Path);
        DateOnly day = new(2026, 11, 6);
        string oldFolder = OldDayFolder(_temp.Path, day);
        Directory.CreateDirectory(oldFolder);
        string oldExecution = Path.Combine(oldFolder, "ejecucion.log");
        string oldErrors = Path.Combine(oldFolder, "errors.log");
        File.WriteAllLines(oldExecution, ["ejecución de la carpeta antigua"]);
        File.WriteAllLines(oldErrors, ["error de la carpeta antigua"]);

        LogFileLocation execution = LogFileCatalog.Execution(paths, day);
        LogFileLocation errors = LogFileCatalog.Errors(paths, day);

        Assert.Equal(oldExecution, execution.Path);
        Assert.Equal("ejecucion.log", execution.Name);
        Assert.Equal(oldErrors, errors.Path);
        Assert.Equal("errors.log", errors.Name);
        Assert.Contains("ejecución de la carpeta antigua", LogFileReader.ReadLastLines(execution.Path, 10));
        Assert.Contains("error de la carpeta antigua", LogFileReader.ReadLastLines(errors.Path, 10));

        // Nada se movió ni se copió a la estructura nueva.
        Assert.True(File.Exists(oldExecution), "El archivo de la carpeta antigua tiene que seguir donde estaba.");
        Assert.False(File.Exists(Path.Combine(NewDayFolder(_temp.Path, day), "ejecucion.log")));
    }

    /// <summary>
    /// Regla 2: si el día tiene bitácoras en las dos estructuras, manda la nueva.
    /// </summary>
    [Fact]
    public void The_new_day_folder_wins_when_the_day_has_logs_in_both_structures()
    {
        AppPaths paths = new(_temp.Path);
        DateOnly day = new(2026, 11, 7);
        string oldFolder = OldDayFolder(_temp.Path, day);
        string newFolder = NewDayFolder(_temp.Path, day);
        Directory.CreateDirectory(oldFolder);
        Directory.CreateDirectory(newFolder);
        string oldFile = Path.Combine(oldFolder, "ejecucion.log");
        string newFile = Path.Combine(newFolder, "ejecucion.log");
        File.WriteAllLines(oldFile, ["la de antes"]);
        File.WriteAllLines(newFile, ["la de ahora"]);

        LogFileLocation execution = LogFileCatalog.Execution(paths, day);

        Assert.Equal(newFile, execution.Path);
        Assert.Contains("la de ahora", LogFileReader.ReadLastLines(execution.Path, 10));
    }

    /// <summary>
    /// Regla 2: el día escrito con los nombres anteriores dentro de la carpeta antigua se sigue leyendo, y el
    /// día nuevo no cambia nada de eso.
    /// </summary>
    [Fact]
    public void A_day_written_with_the_old_file_names_is_still_read_from_the_old_day_folder()
    {
        AppPaths paths = new(_temp.Path);
        DateOnly day = new(2026, 11, 5);
        string oldFolder = OldDayFolder(_temp.Path, day);
        Directory.CreateDirectory(oldFolder);
        string oldExecution = Path.Combine(oldFolder, "execution.log");
        string oldErrors = Path.Combine(oldFolder, "errors.log");
        File.WriteAllLines(oldExecution, ["ejecución con el nombre anterior"]);
        File.WriteAllLines(oldErrors, ["error con el nombre anterior"]);

        LogFileLocation execution = LogFileCatalog.Execution(paths, day);
        LogFileLocation errors = LogFileCatalog.Errors(paths, day);

        Assert.Equal(oldExecution, execution.Path);
        Assert.Equal("execution.log", execution.Name);
        Assert.Equal(oldErrors, errors.Path);
        Assert.Equal("errors.log", errors.Name);
        Assert.True(File.Exists(oldExecution));
        Assert.True(File.Exists(oldErrors));
    }

    /// <summary>
    /// Regla 2: el día que no tiene bitácoras en ninguna de las dos estructuras se resuelve contra la carpeta
    /// nueva y se lee vacío: «no hay nada para ese día» no se confunde con la carpeta antigua.
    /// </summary>
    [Fact]
    public void A_day_without_logs_in_either_structure_resolves_to_the_new_day_folder_and_reads_empty()
    {
        AppPaths paths = new(_temp.Path);
        DateOnly day = new(2019, 3, 7);
        string newFolder = NewDayFolder(_temp.Path, day);

        IReadOnlyList<LogFileLocation> files = LogFileCatalog.All(paths, day);

        Assert.All(files, file => Assert.Equal(newFolder, Path.GetDirectoryName(file.Path)));
        Assert.All(files, file => Assert.False(File.Exists(file.Path)));
        Assert.All(files, file => Assert.Empty(LogFileReader.ReadLastLines(file.Path, 10)));
        Assert.False(
            Directory.Exists(OldDayFolder(_temp.Path, day)),
            "Un día sin bitácoras no puede resolverse contra la carpeta antigua.");
    }
}
