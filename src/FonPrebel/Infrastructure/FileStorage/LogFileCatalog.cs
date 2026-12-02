using System.IO;

namespace FonPrebel.Infrastructure.FileStorage;

/// <summary>
/// Una bitácora del día: el nombre con el que se lee y se vacía, y la ruta de su archivo.
/// </summary>
/// <param name="Name">Nombre exacto del archivo, por ejemplo <c>ejecucion.log</c>.</param>
/// <param name="Path">Ruta completa del archivo del día.</param>
public sealed record LogFileLocation(string Name, string Path);

/// <summary>
/// Las tres bitácoras del día y el día que se escribió con el nombre anterior (§2.29, spec 0.30, regla 1): el
/// archivo vigente se llama en español, y un día anterior se sigue leyendo de <c>execution.log</c> y
/// <c>errores.log</c>.
/// </summary>
/// <remarks>
/// <para>
/// La resolución es de sólo lectura: mira qué archivo existe y devuelve ese, sin renombrar, mover ni borrar nada.
/// Un día que tiene las dos cosas —el nombre anterior y el nuevo, porque se escribió en los dos— se lee del
/// nombre vigente, que es el que la aplicación sigue usando.
/// </para>
/// <para>
/// Vive acá y no en la pantalla para que la lectura del panel y el vaciado de su botón pregunten lo mismo y no
/// puedan apuntar a archivos distintos.
/// </para>
/// </remarks>
public static class LogFileCatalog
{
    /// <summary>La bitácora de ejecución del día: la vigente o, si el día es anterior, la del nombre anterior.</summary>
    public static LogFileLocation Execution(AppPaths paths, DateOnly day) =>
        Locate(
            paths.ExecutionLogPath(day),
            AppPaths.ExecutionLogFileName,
            paths.LegacyExecutionLogPath(day),
            AppPaths.LegacyExecutionLogFileName);

    /// <summary>La bitácora de errores del día, con la misma regla del nombre anterior.</summary>
    public static LogFileLocation Errors(AppPaths paths, DateOnly day) =>
        Locate(
            paths.ErrorLogPath(day),
            AppPaths.ErrorLogFileName,
            paths.LegacyErrorLogPath(day),
            AppPaths.LegacyErrorLogFileName);

    /// <summary>La bitácora de incongruencias del día. Nunca cambió de nombre: es la vigente.</summary>
    public static LogFileLocation Inconsistencies(AppPaths paths, DateOnly day) =>
        new(AppPaths.InconsistencyLogFileName, paths.InconsistencyLogPath(day));

    /// <summary>Las tres bitácoras del día, en el orden de la pantalla: ejecución, errores, incongruencias.</summary>
    public static IReadOnlyList<LogFileLocation> All(AppPaths paths, DateOnly day) =>
    [
        Execution(paths, day),
        Errors(paths, day),
        Inconsistencies(paths, day),
    ];

    /// <summary>
    /// Elige el archivo del día: el vigente cuando existe o cuando tampoco existe el anterior —así un día sin
    /// bitácoras se lee igual de vacío— y el anterior cuando es el único que está.
    /// </summary>
    private static LogFileLocation Locate(
        string currentPath,
        string currentName,
        string legacyPath,
        string legacyName) =>
        File.Exists(currentPath) || !File.Exists(legacyPath)
            ? new LogFileLocation(currentName, currentPath)
            : new LogFileLocation(legacyName, legacyPath);
}
