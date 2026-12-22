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
/// S159 (spec 0.57, reglas 1 y 2): cada bitácora se busca en este orden —la estructura nueva primero— y se
/// devuelve la primera que existe:
/// </para>
/// <list type="number">
/// <item><description>la carpeta nueva del día, <c>Logs\AAAA\MES EN LETRAS\DÍA\</c>, con el nombre vigente;</description></item>
/// <item><description>la carpeta antigua del día, <c>Logs\AAAA-MM-DD\</c>, con el nombre vigente;</description></item>
/// <item><description>la carpeta antigua del día con el nombre anterior (<c>execution.log</c>, <c>errors.log</c>).</description></item>
/// </list>
/// <para>
/// La resolución es de sólo lectura: mira qué archivo existe y devuelve ese, sin renombrar, mover, copiar ni borrar
/// nada. Un día sin bitácoras en ninguna de las dos estructuras se resuelve contra la carpeta nueva, así se lee
/// vacío y la pantalla lo informa como «no hay nada para ese día» (<see cref="FonPrebel.Infrastructure.Logging.LogFileLocator"/>).
/// </para>
/// <para>
/// Vive acá y no en la pantalla para que la lectura del panel y el vaciado de su botón pregunten lo mismo y no
/// puedan apuntar a archivos distintos.
/// </para>
/// </remarks>
public static class LogFileCatalog
{
    /// <summary>La bitácora de ejecución del día: la vigente o, si el día es anterior, la del nombre anterior.</summary>
    public static LogFileLocation Execution(AppPaths paths, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(paths);

        return Locate(
            (AppPaths.ExecutionLogFileName, paths.ExecutionLogPath(day)),
            (AppPaths.ExecutionLogFileName, LegacyDayFile(paths, day, AppPaths.ExecutionLogFileName)),
            (AppPaths.LegacyExecutionLogFileName, paths.LegacyExecutionLogPath(day)));
    }

    /// <summary>La bitácora de errores del día, con la misma regla del nombre anterior.</summary>
    public static LogFileLocation Errors(AppPaths paths, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(paths);

        return Locate(
            (AppPaths.ErrorLogFileName, paths.ErrorLogPath(day)),
            (AppPaths.ErrorLogFileName, LegacyDayFile(paths, day, AppPaths.ErrorLogFileName)),
            (AppPaths.LegacyErrorLogFileName, paths.LegacyErrorLogPath(day)));
    }

    /// <summary>La bitácora de incongruencias del día. Nunca cambió de nombre: tiene la carpeta nueva y la antigua.</summary>
    public static LogFileLocation Inconsistencies(AppPaths paths, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(paths);

        return Locate(
            (AppPaths.InconsistencyLogFileName, paths.InconsistencyLogPath(day)),
            (AppPaths.InconsistencyLogFileName, LegacyDayFile(paths, day, AppPaths.InconsistencyLogFileName)));
    }

    /// <summary>Las tres bitácoras del día, en el orden de la pantalla: ejecución, errores, incongruencias.</summary>
    public static IReadOnlyList<LogFileLocation> All(AppPaths paths, DateOnly day) =>
    [
        Execution(paths, day),
        Errors(paths, day),
        Inconsistencies(paths, day),
    ];

    /// <summary>Ruta de un archivo con su nombre vigente dentro de la carpeta antigua del día.</summary>
    private static string LegacyDayFile(AppPaths paths, DateOnly day, string fileName) =>
        Path.Combine(paths.LogsLegacyDayDirectory(day), fileName);

    /// <summary>
    /// Devuelve el primer archivo que existe, en el orden recibido —el nuevo primero, después la carpeta antigua—;
    /// si no existe ninguno, el primero, que es el de la estructura nueva.
    /// </summary>
    private static LogFileLocation Locate(params (string Name, string Path)[] candidates)
    {
        foreach ((string name, string path) in candidates)
        {
            if (File.Exists(path))
            {
                return new LogFileLocation(name, path);
            }
        }

        return new LogFileLocation(candidates[0].Name, candidates[0].Path);
    }
}
