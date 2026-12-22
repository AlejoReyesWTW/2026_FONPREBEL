using System.Globalization;
using System.IO;
using FonPrebel.Application.Services;

namespace FonPrebel.Infrastructure.FileStorage;

/// <summary>
/// Rutas locales de la aplicación (S5): una raíz única por usuario, con la base, las bitácoras y la carpeta de
/// salida. Ninguna ruta absoluta está escrita en el código: la raíz se recibe por constructor y el constructor sin
/// parámetros usa <c>%LOCALAPPDATA%</c>. Las carpetas se crean cuando se consultan, de modo que la app sólo
/// necesita permisos de usuario.
/// </summary>
/// <remarks>
/// S159 (spec 0.57): la bitácora no vive bajo la raíz de datos locales sino en la subcarpeta <c>Logs</c> de la
/// <b>raíz de las salidas</b> —la carpeta configurada por el analista o, sin ella, <c>Salida</c> local—: la regla
/// de esa ruta está en un único lugar, <see cref="LogPathProvider"/>, y esta clase sólo la expone con las rutas de
/// los archivos de cada día.
/// </remarks>
public sealed class AppPaths
{
    /// <summary>Nombre de la carpeta de la aplicación dentro de los datos locales del usuario.</summary>
    public const string ApplicationFolderName = "FonPrebel";

    /// <summary>Subcarpeta de la base SQLite local.</summary>
    public const string DatabaseFolderName = "Database";

    /// <summary>Subcarpeta de la bitácora dentro de la raíz de las salidas (S159).</summary>
    public const string LogsFolderName = LogPathProvider.LogsFolderName;

    /// <summary>Subcarpeta de los informes y PDFs generados.</summary>
    public const string SalidaFolderName = "Salida";

    /// <summary>
    /// Subcarpeta del navegador (§2.30 r2, spec 0.31): el perfil de Edge vive dentro de los datos locales de la
    /// aplicación, nunca fuera de ellos ni en la carpeta de instalación.
    /// </summary>
    public const string EdgeFolderName = "Edge";

    /// <summary>Nombre del perfil de Edge que conserva la sesión de Outlook entre corridas y reinicios.</summary>
    public const string OutlookProfileFolderName = "Outlook";

    /// <summary>Nombre exacto de la bitácora de ejecución (§2.29, spec 0.30, regla 1).</summary>
    public const string ExecutionLogFileName = "ejecucion.log";

    /// <summary>Nombre exacto de la bitácora de errores (§2.29, spec 0.30, regla 1).</summary>
    public const string ErrorLogFileName = "errores.log";

    /// <summary>Nombre exacto de la bitácora de incongruencias de datos (S57).</summary>
    public const string InconsistencyLogFileName = "inconsistencias.log";

    /// <summary>
    /// Nombre con el que se escribieron las bitácoras de ejecución hasta la spec 0.30. Los días anteriores lo
    /// conservan: cambiar el nombre no renombra el pasado ni borra nada (§2.29, regla 1).
    /// </summary>
    public const string LegacyExecutionLogFileName = "execution.log";

    /// <summary>Nombre anterior de la bitácora de errores; los días anteriores lo conservan.</summary>
    public const string LegacyErrorLogFileName = "errors.log";

    /// <summary>
    /// Formato de la carpeta diaria de las bitácoras escritas antes de S159 (spec 0.57, regla 5): <c>AAAA-MM-DD</c>.
    /// Se conserva porque el nombre ya está en el disco; cambiar de formato no renombra ni borra el pasado.
    /// </summary>
    public const string DayFolderFormat = LogPathProvider.LegacyDayFolderFormat;

    private LogPathProvider? _logPaths;

    /// <summary>Raíz por defecto: <c>%LOCALAPPDATA%\FonPrebel</c> del usuario que ejecuta la app.</summary>
    public AppPaths()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ApplicationFolderName))
    {
    }

    /// <summary>Crea las rutas sobre la raíz indicada; permite probar con un directorio temporal.</summary>
    public AppPaths(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new ArgumentException("La raíz de datos locales no puede estar vacía.", nameof(root));
        }

        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
    }

    /// <summary>Raíz de los datos locales del usuario.</summary>
    public string Root { get; }

    /// <summary>
    /// S159 (spec 0.57): devuelve la carpeta de salida configurada por el analista (<c>Output.Folder</c>), o nula si
    /// no la hay. La conecta <see cref="FonPrebel.Infrastructure.Logging.LogPathProvider"/> al armarse la aplicación;
    /// sin ella —o en las pruebas— la bitácora usa la salida local <c>%LOCALAPPDATA%\FonPrebel\Salida\Logs</c>.
    /// </summary>
    public Func<string?>? OutputFolderSource { get; set; }

    /// <summary>Carpeta de la base SQLite local.</summary>
    public string DatabaseDirectory => Create(Path.Combine(Root, DatabaseFolderName));

    /// <summary>Carpeta de informes y PDFs generados.</summary>
    public string SalidaDirectory => Create(Path.Combine(Root, SalidaFolderName));

    /// <summary>
    /// S159 (spec 0.57): la carpeta <c>Logs</c> de la bitácora —subcarpeta de la raíz de las salidas—, donde viven
    /// las bitácoras del día y las copias de lo que se vacía. La regla está en <see cref="LogPathProvider"/>.
    /// </summary>
    public string LogsDirectory => LogPaths.LogsDirectory;

    /// <summary>
    /// S159 (spec 0.57, regla 5): la raíz antigua de la bitácora, <c>&lt;datos locales&gt;\Logs</c>, donde quedaron
    /// los días ya escritos (<c>AAAA-MM-DD</c>). Sólo se nombra para leer lo que ya está: no se crea ni se borra.
    /// </summary>
    public string LegacyLogsDirectory => Path.Combine(Root, LogsFolderName);

    /// <summary>
    /// §2.30 r2: perfil propio y persistente de Edge para Outlook web. Vive dentro de los datos locales de la
    /// aplicación (<c>%LOCALAPPDATA%\FonPrebel\Edge\Outlook</c>) y no se borra al cerrar la aplicación, así la
    /// sesión de Outlook no se pierde entre corridas.
    /// </summary>
    public string OutlookProfileDirectory =>
        Create(Path.Combine(Root, EdgeFolderName, OutlookProfileFolderName));

    /// <summary>
    /// S159 (spec 0.57, regla 4): la carpeta del día de la bitácora, <c>&lt;Logs&gt;\AAAA\MES EN LETRAS\DÍA</c>. La
    /// crea el sistema —junto con la carpeta <c>Logs</c>, que queda oculta— al escribir la primera línea del día.
    /// </summary>
    public string LogsDayDirectory(DateOnly date) => LogPaths.DayDirectory(date);

    /// <summary>
    /// S159 (spec 0.57, regla 4): la carpeta de las copias de las bitácoras vaciadas,
    /// <c>&lt;Logs&gt;\Respaldos\AAAA\MES EN LETRAS\DÍA</c>, al mismo nivel que la carpeta del año.
    /// </summary>
    public string LogsBackupDirectory(DateOnly date) => LogPaths.BackupDirectory(date);

    /// <summary>
    /// S159 (spec 0.57, regla 5): la carpeta antigua del día, <c>&lt;datos locales&gt;\Logs\AAAA-MM-DD</c>, la de las
    /// bitácoras escritas antes de esta regla. Sólo se nombra para leer lo que ya está: no se crea ni se borra.
    /// </summary>
    public string LogsLegacyDayDirectory(DateOnly date) => LogPaths.LegacyDayDirectory(date);

    /// <summary>Ruta de <c>ejecucion.log</c> para el día indicado.</summary>
    public string ExecutionLogPath(DateOnly date) => LogPaths.DayFile(date, ExecutionLogFileName);

    /// <summary>Ruta de <c>errores.log</c> para el día indicado.</summary>
    public string ErrorLogPath(DateOnly date) => LogPaths.DayFile(date, ErrorLogFileName);

    /// <summary>Ruta de <c>inconsistencias.log</c> para el día indicado (S57).</summary>
    public string InconsistencyLogPath(DateOnly date) => LogPaths.DayFile(date, InconsistencyLogFileName);

    /// <summary>
    /// Ruta de <c>execution.log</c>, el nombre anterior de la bitácora de ejecución (§2.29, regla 1), en la carpeta
    /// antigua del día: es donde quedaron los días ya escritos.
    /// </summary>
    public string LegacyExecutionLogPath(DateOnly date) =>
        Path.Combine(LogsLegacyDayDirectory(date), LegacyExecutionLogFileName);

    /// <summary>
    /// Ruta de <c>errors.log</c>, el nombre anterior de la bitácora de errores (§2.29, regla 1), en la carpeta
    /// antigua del día.
    /// </summary>
    public string LegacyErrorLogPath(DateOnly date) =>
        Path.Combine(LogsLegacyDayDirectory(date), LegacyErrorLogFileName);

    /// <summary>El punto único de las rutas de la bitácora (S159), con la carpeta de salida de esta aplicación.</summary>
    private LogPathProvider LogPaths =>
        _logPaths ??= new LogPathProvider(
            Root,
            SalidaDirectory,
            () => OutputFolderSource?.Invoke());

    private static string Create(string directory)
    {
        Directory.CreateDirectory(directory);

        return directory;
    }
}
