using System.Globalization;
using System.IO;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Services;

/// <summary>
/// S159 (spec 0.57): <b>el único lugar donde se decide dónde vive la bitácora</b>, para que escribir, leer,
/// respaldar y mostrar su ruta en Configuración usen la misma regla.
/// </summary>
/// <remarks>
/// <para>
/// La carpeta configurada es la <b>raíz</b> de las salidas y la bitácora es su subcarpeta <c>Logs</c>: con
/// <c>…\Pruebas</c> configurada, la bitácora queda en <c>…\Pruebas\Logs</c>. Sin carpeta configurada se usa la
/// salida local de la aplicación: <c>%LOCALAPPDATA%\FonPrebel\Salida\Logs</c>. La carpeta la crea el sistema y queda
/// <b>oculta</b> (atributo «oculto» de Windows) para que no se mezcle con los PDFs en el Explorador del analista.
/// </para>
/// <para>
/// Dentro de <c>Logs\</c>: las bitácoras del día van en <c>&lt;AAAA&gt;\&lt;MES EN LETRAS&gt;\&lt;DÍA&gt;\</c>
/// —la misma estructura que la carpeta del día de las salidas, pero sin la carpeta del lote— y las copias de lo que
/// se vacía, en <c>Descartados\&lt;AAAA&gt;\&lt;MES EN LETRAS&gt;\&lt;DÍA&gt;\</c>, al mismo nivel que la carpeta
/// del año. Los días ya escritos se siguen buscando donde estaban:
/// <c>%LOCALAPPDATA%\FonPrebel\Logs\&lt;AAAA-MM-DD&gt;</c>.
/// </para>
/// </remarks>
public sealed class LogPathProvider : ILogPathProvider
{
    /// <summary>Nombre fijo de la subcarpeta de la bitácora dentro de la raíz de las salidas.</summary>
    public const string LogsFolderName = "Logs";

    /// <summary>S163: subcarpeta de las copias de las bitácoras borradas, dentro de <see cref="LogsFolderName"/>.</summary>
    public const string BackupFolderName = "Descartados";

    /// <summary>Formato de la carpeta diaria de los días ya escritos: <c>AAAA-MM-DD</c>.</summary>
    public const string LegacyDayFolderFormat = "yyyy-MM-dd";

    /// <summary>Cada cuánto se vuelve a leer la carpeta de salida configurada cuando viene del almacén.</summary>
    private static readonly TimeSpan DefaultRefreshInterval = TimeSpan.FromSeconds(2);

    private readonly string _localDataRoot;
    private readonly string _localOutputRoot;
    private readonly Func<string?>? _configuredOutputFolder;
    private readonly IAppConfigurationStore? _store;
    private readonly TimeSpan _refreshInterval;
    private readonly object _sync = new();

    private string? _cachedOutputFolder;
    private DateTime _readAtUtc = DateTime.MinValue;

    /// <summary>
    /// Resolvedor con la carpeta de salida que se le entregue por función; no toca la base. Es el que usa
    /// <see cref="FonPrebel.Infrastructure.FileStorage.AppPaths"/>.
    /// </summary>
    /// <param name="localDataRoot">Raíz de los datos locales: donde quedaron los días ya escritos (<c>Logs</c>).</param>
    /// <param name="localOutputRoot">Raíz de la salida local: donde va la bitácora si no hay carpeta configurada.</param>
    /// <param name="configuredOutputFolder">Devuelve la carpeta de salida configurada, o nula si no hay.</param>
    public LogPathProvider(string localDataRoot, string localOutputRoot, Func<string?> configuredOutputFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localDataRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(localOutputRoot);
        ArgumentNullException.ThrowIfNull(configuredOutputFolder);

        _localDataRoot = localDataRoot;
        _localOutputRoot = localOutputRoot;
        _configuredOutputFolder = configuredOutputFolder;
        _refreshInterval = TimeSpan.Zero;
    }

    /// <summary>
    /// Resolvedor conectado al almacén de configuración: lee la carpeta de salida configurada
    /// (<c>Output.Folder</c>) y la vuelve a leer cada <paramref name="refreshInterval"/> para seguir un cambio
    /// hecho en Configuración sin reiniciar la aplicación.
    /// </summary>
    /// <param name="localDataRoot">Raíz de los datos locales: donde quedaron los días ya escritos (<c>Logs</c>).</param>
    /// <param name="localOutputRoot">Raíz de la salida local: donde va la bitácora si no hay carpeta configurada.</param>
    /// <param name="store">Almacén de parámetros de la aplicación.</param>
    /// <param name="refreshInterval">Cada cuánto se vuelve a leer; nulo usa dos segundos.</param>
    public LogPathProvider(
        string localDataRoot,
        string localOutputRoot,
        IAppConfigurationStore store,
        TimeSpan? refreshInterval = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localDataRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(localOutputRoot);
        ArgumentNullException.ThrowIfNull(store);

        _localDataRoot = localDataRoot;
        _localOutputRoot = localOutputRoot;
        _store = store;
        _refreshInterval = refreshInterval ?? DefaultRefreshInterval;
    }

    /// <inheritdoc />
    public string LogsDirectory => ResolveLogsDirectory();

    /// <inheritdoc />
    public string DayDirectory(DateOnly day)
    {
        EnsureLogsDirectory();

        return CreateDayFolder(LogsDirectory, day);
    }

    /// <inheritdoc />
    public string DayFile(DateOnly day, string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        return Path.Combine(DayDirectory(day), fileName);
    }

    /// <inheritdoc />
    public string BackupDirectory(DateOnly day)
    {
        EnsureLogsDirectory();

        return CreateDayFolder(Path.Combine(LogsDirectory, BackupFolderName), day);
    }

    /// <inheritdoc />
    public string LegacyDayDirectory(DateOnly day) =>
        Path.Combine(_localDataRoot, LogsFolderName, day.ToString(LegacyDayFolderFormat, CultureInfo.InvariantCulture));

    /// <summary>
    /// La carpeta de salida configurada tal como está guardada, o nula cuando el analista no la ha configurado. En el
    /// resolvedor conectado al almacén se relee cada tanto; si la lectura falla se conserva la última conocida y el
    /// fallo no sube: una bitácora nunca puede tumbar la aplicación.
    /// </summary>
    public string? ConfiguredOutputFolder()
    {
        if (_store is null)
        {
            return _configuredOutputFolder!();
        }

        lock (_sync)
        {
            if (DateTime.UtcNow - _readAtUtc >= _refreshInterval)
            {
                // La marca se pone antes de leer: si la lectura falla y anota en la bitácora, esa línea no puede
                // volver a entrar acá y quedar esperándose a sí misma.
                _readAtUtc = DateTime.UtcNow;
                (bool succeeded, string? value) = ReadConfiguredOutputFolder();

                if (succeeded)
                {
                    _cachedOutputFolder = value;
                }
            }

            return _cachedOutputFolder;
        }
    }

    private (bool Succeeded, string? Value) ReadConfiguredOutputFolder()
    {
        try
        {
            ConfigurationReadResult<string> read = _store!
                .ReadTextAsync(AppConfigurationKeys.OutputFolder)
                .GetAwaiter()
                .GetResult();

            return read.Succeeded ? (true, read.Value) : (false, null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return (false, null);
        }
    }

    private string ResolveLogsDirectory()
    {
        string? configured = ConfiguredOutputFolder();

        // S159 (regla 7): la carpeta configurada es la raíz de las salidas y adentro va «Logs». Si no hay carpeta
        // configurada, la raíz es la salida local de la aplicación.
        string root = string.IsNullOrWhiteSpace(configured) ? _localOutputRoot : configured.Trim();

        return Path.Combine(root, LogsFolderName);
    }

    /// <summary>
    /// Crea la carpeta <c>Logs</c> y la deja oculta (S159). Si el sistema no puede aplicar el atributo —permisos,
    /// por ejemplo— no es un error: la carpeta se crea igual y la aplicación sigue funcionando.
    /// </summary>
    private void EnsureLogsDirectory()
    {
        string directory = LogsDirectory;

        try
        {
            Directory.CreateDirectory(directory);

            FileAttributes attributes = File.GetAttributes(directory);

            if ((attributes & FileAttributes.Hidden) == 0)
            {
                File.SetAttributes(directory, attributes | FileAttributes.Hidden);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // La bitácora no puede fallar por esto: el archivo del día se escribe igual y lo crea el propio destino.
        }
    }

    /// <summary>La carpeta del día —o la de sus copias— dentro de la raíz recibida, creada por el sistema.</summary>
    private string CreateDayFolder(string root, DateOnly day)
    {
        string folder = Path.Combine(root, YearFolder(day), MonthFolder(day), DayFolder(day));

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Igual que con el atributo oculto: el destino de la bitácora crea el archivo aunque la carpeta falle.
        }

        return folder;
    }

    private static string YearFolder(DateOnly day) =>
        day.Year.ToString("0000", CultureInfo.InvariantCulture);

    private static string MonthFolder(DateOnly day) =>
        BatchFolderResolver.MonthFolder(day.Month);

    private static string DayFolder(DateOnly day) =>
        day.Day.ToString(CultureInfo.InvariantCulture);
}
