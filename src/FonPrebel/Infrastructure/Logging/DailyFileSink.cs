using System.IO;
using Serilog;
using Serilog.Core;
using Serilog.Debugging;
using Serilog.Events;
using Serilog.Formatting;

namespace FonPrebel.Infrastructure.Logging;

/// <summary>
/// Destino de archivo con rotación por día en la carpeta del día (S17 y S159): <c>Logs\AAAA\MES EN
/// LETRAS\DÍA\</c>. Serilog.Sinks.File no admite la fecha dentro de la ruta, así que el archivo del día se
/// abre y se cierra cuando cambia la fecha del evento: el resultado es
/// <c>Logs\2026\DICIEMBRE\22\ejecucion.log</c> sin sufijos, y la UI puede leerlo mientras se escribe porque
/// el archivo se abre compartido. La carpeta del día la crea la ruta que se recibe, al escribir la primera línea.
/// </summary>
internal sealed class DailyFileSink : ILogEventSink, IDisposable
{
    /// <summary>
    /// Cada cuánto se vuelve a preguntar la ruta del día: la raíz de la bitácora sigue a la carpeta de salida
    /// configurada, así que si el analista la cambia y guarda, las líneas siguientes ya van al lugar nuevo (S159).
    /// </summary>
    private static readonly TimeSpan PathCheckInterval = TimeSpan.FromSeconds(2);

    private readonly Func<DateOnly, string> _pathForDay;
    private readonly Func<DateOnly, string> _clearPathForDay;
    private readonly ITextFormatter _formatter;
    private readonly object _sync = new();

    private Logger? _currentLogger;
    private DateOnly? _currentDay;
    private string? _currentPath;
    private DateTime _lastPathCheckUtc;

    /// <param name="pathForDay">Ruta del archivo del día donde se escribe; la crea la propia ruta.</param>
    /// <param name="formatter">Formato de la línea de bitácora.</param>
    /// <param name="clearPathForDay">
    /// Ruta del archivo que se vacía para un día. Es la que resuelve el mismo archivo que la pantalla muestra: un
    /// día anterior puede estar en la carpeta antigua o con el nombre anterior (§2.29, regla 1, y S159). Nula para
    /// vaciar el mismo archivo donde se escribe.
    /// </param>
    public DailyFileSink(
        Func<DateOnly, string> pathForDay,
        ITextFormatter formatter,
        Func<DateOnly, string>? clearPathForDay = null)
    {
        _pathForDay = pathForDay ?? throw new ArgumentNullException(nameof(pathForDay));
        _formatter = formatter ?? throw new ArgumentNullException(nameof(formatter));
        _clearPathForDay = clearPathForDay ?? pathForDay;
    }

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        DateOnly day = DateOnly.FromDateTime(logEvent.Timestamp.LocalDateTime);

        lock (_sync)
        {
            try
            {
                if (_currentLogger is null
                    || _currentDay != day
                    || DateTime.UtcNow - _lastPathCheckUtc >= PathCheckInterval)
                {
                    string path = _pathForDay(day);

                    if (_currentLogger is null
                        || _currentDay != day
                        || !string.Equals(path, _currentPath, StringComparison.OrdinalIgnoreCase))
                    {
                        OpenDay(day, path);
                    }

                    _lastPathCheckUtc = DateTime.UtcNow;
                }

                _currentLogger!.Write(logEvent);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Un fallo al escribir la bitácora no puede tumbar la aplicación: se anota en el
                // autoreporte de Serilog y el proceso sigue.
                SelfLog.WriteLine("No se pudo escribir la bitácora del día {0}: {1}", day, exception.Message);
            }
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            CloseDay();
        }
    }

    /// <summary>
    /// Vacía el archivo del día indicado (§2.29, spec 0.29, regla 5). Si ese día es el que está abierto, se cierra
    /// primero —el escritor no puede quedarse con una posición que ya no existe— y la próxima línea lo vuelve a
    /// abrir. Días anteriores se vacían igual porque sólo se abren al escribir, y se vacía el archivo que la
    /// pantalla muestra para ese día.
    /// </summary>
    internal void Clear(DateOnly day)
    {
        lock (_sync)
        {
            if (_currentDay == day)
            {
                CloseDay();
            }

            string path = _clearPathForDay(day);

            if (!File.Exists(path))
            {
                return;
            }

            // El vaciado es una acción del analista: si falla, la pantalla tiene que decirlo. Por eso el error
            // sube en lugar de quedar sólo en el autoreporte, como sí hace una escritura de línea.
            using FileStream stream = new(
                path,
                FileMode.Truncate,
                FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete);
        }
    }

    private void OpenDay(DateOnly day, string path)
    {
        CloseDay();

        _currentLogger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .WriteTo.File(
                formatter: _formatter,
                path: path,
                restrictedToMinimumLevel: LogEventLevel.Verbose,
                buffered: false,
                shared: true)
            .CreateLogger();

        _currentDay = day;
        _currentPath = path;
    }

    private void CloseDay()
    {
        _currentLogger?.Dispose();
        _currentLogger = null;
        _currentDay = null;
        _currentPath = null;
    }
}
