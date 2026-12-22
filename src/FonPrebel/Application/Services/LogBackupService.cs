using System.ComponentModel;
using System.Globalization;
using System.IO;
using FonPrebel.Application.Interfaces;
using Serilog;

namespace FonPrebel.Application.Services;

/// <summary>
/// S160 (spec 0.57, §2.29 regla 3): la copia de respaldo de la bitácora antes de vaciarla, igual que el respaldo del
/// Excel de insumos (A32 y S158). Copia el archivo entero a
/// <c>&lt;raíz de salida&gt;\Logs\Respaldos\&lt;AAAA&gt;\&lt;MES EN LETRAS&gt;\&lt;DÍA&gt;\</c> con la hora en el
/// nombre —<c>ejecucion 2026-12-22 11-36.log</c>— y verifica que la copia tenga el mismo tamaño que el original.
/// </summary>
/// <remarks>
/// <para>
/// El nombre lo forman el del log sin extensión, la fecha del día y la hora de la solicitud con los dos puntos
/// cambiados por guiones, que es lo que Windows acepta en un nombre de archivo. Si ese nombre ya está ocupado —dos
/// borrados en el mismo minuto— se agrega un contador, <c>ejecucion 2026-12-22 11-36 (2).log</c>: nunca se pisa
/// una copia anterior, porque la carpeta del día acumula una por cada vez que se borra o se ejecuta.
/// </para>
/// <para>
/// La carpeta la resuelve <see cref="ILogPathProvider.BackupDirectory"/>, el mismo punto único de las rutas de la
/// bitácora: la copia vive dentro del <c>Logs</c> oculto, junto a los archivos del día.
/// </para>
/// </remarks>
public sealed class LogBackupService : ILogBackupService
{
    /// <summary>Formato de la hora en el nombre de la copia: <c>AAAA-MM-DD HH-mm</c>.</summary>
    public const string TimeFormat = "yyyy-MM-dd HH-mm";

    /// <summary>Las tres bitácoras del día, en el orden de la pantalla.</summary>
    private static readonly string[] DayLogFileNames =
    [
        "ejecucion.log",
        "errores.log",
        "inconsistencias.log",
    ];

    private readonly ILogPathProvider _paths;

    /// <param name="paths">El punto único de las rutas de la bitácora y de su carpeta de respaldos.</param>
    public LogBackupService(ILogPathProvider paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    /// <inheritdoc />
    public LogBackupResult? Backup(string sourcePath, DateOnly day, DateTime requestedAtLocal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        // «Si hay»: una bitácora que no existe o que está en cero no tiene nada que conservar.
        if (!File.Exists(sourcePath))
        {
            return null;
        }

        long sourceBytes = new FileInfo(sourcePath).Length;

        if (sourceBytes == 0)
        {
            return null;
        }

        string fileName = Path.GetFileName(sourcePath);
        string folder = _paths.BackupDirectory(day);
        string destination;

        try
        {
            Directory.CreateDirectory(folder);
            destination = NextFreePath(folder, fileName, day, requestedAtLocal);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new LogBackupException(
                $"No se pudo crear la carpeta de respaldos de {fileName}: {Reason(exception)}.",
                exception);
        }

        try
        {
            File.Copy(sourcePath, destination, overwrite: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new LogBackupException(
                $"No se pudo copiar {fileName} a la carpeta de respaldos: {Reason(exception)}.",
                exception);
        }

        long copyBytes = new FileInfo(destination).Length;

        if (copyBytes != new FileInfo(sourcePath).Length)
        {
            Discard(destination);

            throw new LogBackupException(
                $"La copia de respaldo de {fileName} no coincide con el original: la copia tiene {copyBytes} " +
                $"bytes y el original {new FileInfo(sourcePath).Length}.");
        }

        return new LogBackupResult(sourcePath, destination, copyBytes);
    }

    /// <inheritdoc />
    public IReadOnlyList<LogBackupResult> BackupDay(DateOnly day, DateTime requestedAtLocal)
    {
        List<LogBackupResult> copies = [];

        foreach (string fileName in DayLogFileNames)
        {
            LogBackupResult? copy = Backup(_paths.DayFile(day, fileName), day, requestedAtLocal);

            if (copy is not null)
            {
                copies.Add(copy);
            }
        }

        return copies;
    }

    /// <summary>
    /// Nombre libre dentro de la carpeta del día: el del log con la fecha y la hora de la solicitud y, si ya está
    /// ocupado, el mismo con un contador. Nunca devuelve un nombre ocupado.
    /// </summary>
    private static string NextFreePath(string folder, string sourceFileName, DateOnly day, DateTime requestedAtLocal)
    {
        string stem = Path.GetFileNameWithoutExtension(sourceFileName);
        string extension = Path.GetExtension(sourceFileName);
        string stamp = day.ToDateTime(TimeOnly.MinValue)
            .Add(requestedAtLocal.TimeOfDay)
            .ToString(TimeFormat, CultureInfo.InvariantCulture);

        string name = $"{stem} {stamp}{extension}";
        string path = Path.Combine(folder, name);
        int counter = 2;

        while (File.Exists(path))
        {
            name = $"{stem} {stamp} ({counter}){extension}";
            path = Path.Combine(folder, name);
            counter++;
        }

        return path;
    }

    /// <summary>Descarta una copia que no pasó la verificación, para que no quede como respaldo válido.</summary>
    private static void Discard(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Si no se puede descartar, el motivo de la falla ya se informó; no se cambia el mensaje por esto.
        }
    }

    private static string Reason(Exception exception) => exception switch
    {
        UnauthorizedAccessException => "no hay permiso para escribir en esa carpeta",
        FileNotFoundException => "el archivo ya no está en esa ubicación",
        _ => "el archivo puede estar abierto en otro programa o la carpeta no admite escritura",
    };
}

/// <summary>
/// S160 (spec 0.57, §2.29 regla 3): el respaldo de la bitácora al empezar una corrida. En la carpeta del día se
/// acumulan tantas copias como veces se borre <b>o se ejecute</b>, así que cada corrida copia lo que la bitácora del
/// día tenía escrito antes de que ella misma empiece a escribir.
/// </summary>
/// <remarks>
/// Se engancha a la señal «en curso» que la pantalla de Ejecución publica en su <see cref="INotifyPropertyChanged"/>:
/// el pasaje de detenida a en curso es el arranque de la corrida, y ocurre antes de que la corrida anote su primera
/// línea del día. No guarda estado propio ni toca los archivos del lote. Si la copia falla, la corrida sigue y el
/// motivo queda en la bitácora: en ese momento todavía no se borra nada.
/// </remarks>
public sealed class RunStartLogBackup : IDisposable
{
    private readonly ILogBackupService _backup;
    private readonly INotifyPropertyChanged _runSource;
    private readonly string _runningPropertyName;
    private readonly Func<bool> _isRunning;
    private readonly Func<DateTime> _now;

    private bool _wasRunning;
    private bool _disposed;

    /// <param name="backup">El servicio que copia la bitácora del día.</param>
    /// <param name="runSource">La pantalla que avisa cuando la corrida pasa a estar en curso.</param>
    /// <param name="runningPropertyName">Nombre de la propiedad que está en verdadero mientras la corrida corre.</param>
    /// <param name="isRunning">Lee esa propiedad.</param>
    /// <param name="now">Reloj local; nulo usa la hora del equipo.</param>
    public RunStartLogBackup(
        ILogBackupService backup,
        INotifyPropertyChanged runSource,
        string runningPropertyName,
        Func<bool> isRunning,
        Func<DateTime>? now = null)
    {
        _backup = backup ?? throw new ArgumentNullException(nameof(backup));
        _runSource = runSource ?? throw new ArgumentNullException(nameof(runSource));
        ArgumentException.ThrowIfNullOrWhiteSpace(runningPropertyName);
        _runningPropertyName = runningPropertyName;
        _isRunning = isRunning ?? throw new ArgumentNullException(nameof(isRunning));
        _now = now ?? (() => DateTime.Now);

        _runSource.PropertyChanged += OnRunPropertyChanged;
    }

    /// <summary>Cantidad de copias de bitácora hechas por corridas empezadas desde que se enganchó.</summary>
    public int BackupCount { get; private set; }

    /// <summary>Último motivo por el que la copia no se pudo hacer; nulo mientras todo haya salido bien.</summary>
    public string? LastError { get; private set; }

    /// <summary>Deja de escuchar la señal de arranque de la corrida.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _runSource.PropertyChanged -= OnRunPropertyChanged;
    }

    private void OnRunPropertyChanged(object? sender, PropertyChangedEventArgs eventArgs)
    {
        if (!string.IsNullOrEmpty(eventArgs.PropertyName)
            && !string.Equals(eventArgs.PropertyName, _runningPropertyName, StringComparison.Ordinal))
        {
            return;
        }

        bool running = _isRunning();
        bool started = running && !_wasRunning;
        _wasRunning = running;

        if (started)
        {
            TakeBackup();
        }
    }

    private void TakeBackup()
    {
        DateTime now = _now();

        try
        {
            IReadOnlyList<LogBackupResult> copies = _backup.BackupDay(DateOnly.FromDateTime(now), now);

            BackupCount += copies.Count;
            LastError = null;
        }
        catch (Exception exception) when (exception is LogBackupException or IOException or UnauthorizedAccessException)
        {
            // Sin respaldo la corrida sigue: todavía no se borró nada y tirar la corrida por una copia sería peor.
            LastError = exception.Message;
            Log.Warning("No se pudo respaldar la bitácora del día al empezar la corrida: {Motivo}", exception.Message);
        }
    }
}
