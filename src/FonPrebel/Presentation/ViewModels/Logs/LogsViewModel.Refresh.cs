using System.IO;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Lectura del disco, activación y refresco automático de la pantalla Logs (S142). Mientras la sección está
/// visible —la vista avisa en <c>Loaded</c> y <c>Unloaded</c>— el panel relee las tres bitácoras cada dos
/// segundos, sin solapar dos lecturas y sin releer cuando los tres archivos no cambiaron.
/// </summary>
/// <remarks>
/// Es el mismo patrón de Historial (<c>HistoryViewModel.Activate/Deactivate</c> e
/// <c>HistoryViewModel.Loading.cs</c>): el refresco inmediato al entrar cubre la navegación entre secciones, y el
/// temporizador cubre lo que la aplicación escribe mientras el analista tiene la pantalla abierta. El botón
/// «Actualizar» sigue existiendo y hace la misma lectura, a pedido.
/// </remarks>
public sealed partial class LogsViewModel
{
    private readonly object _timersSync = new();
    private readonly SemaphoreSlim _readGate = new(1, 1);
    private readonly SynchronizationContext? _uiContext =
        SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext
            ? SynchronizationContext.Current
            : null;

    private Timer? _refreshTimer;
    private LogFilesStamp _lastStamp;
    private int _refreshInFlight;
    private int _refreshTickPending;

    /// <summary>
    /// Verdadero mientras la sección está visible. Lo escribe el hilo de interfaz y lo leen el hilo del
    /// temporizador y la lectura en segundo plano, así que se declara <c>volatile</c> (S149).
    /// </summary>
    private volatile bool _isActive;

    /// <summary>Intervalo del refresco automático mientras la sección está visible (S142); inyectable en pruebas.</summary>
    internal TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Seam de pruebas (S149): se invoca dentro de la lectura en segundo plano de un tick automático, antes de
    /// mirar los archivos. En producción queda nula; una prueba la usa para retener la vuelta y cerrar la
    /// sección con la lectura en curso.
    /// </summary>
    internal Action? AutomaticReadEntered { get; set; }

    /// <summary>Verdadero mientras un tick automático está en vuelo, pendiente de despachar o ejecutándose.</summary>
    internal bool IsAutomaticRefreshPending => Volatile.Read(ref _refreshTickPending) != 0;

    /// <summary>
    /// Lecturas completas del disco hechas por la pantalla. Permite comprobar que un tick sin cambios en los
    /// archivos no vuelve a releerlos.
    /// </summary>
    internal int FileReads { get; private set; }

    /// <summary>
    /// Se llama al mostrarse la vista: lee el disco en el acto —así lo escrito desde la última visita ya está a la
    /// vista al entrar— y arranca el refresco automático.
    /// </summary>
    public void Activate()
    {
        _isActive = true;
        RefreshCommand.Execute(null);
        StartPeriodicRefresh();
    }

    /// <summary>
    /// Se llama al cerrarse la vista: detiene el refresco automático. Lo que está en pantalla se conserva y una
    /// lectura en curso termina sola, sin dejar el panel a medias.
    /// </summary>
    public void Deactivate()
    {
        _isActive = false;
        StopPeriodicRefresh();
    }

    private void StartPeriodicRefresh()
    {
        if (RefreshInterval <= TimeSpan.Zero)
        {
            return;
        }

        lock (_timersSync)
        {
            _refreshTimer?.Dispose();
            _refreshTimer = new Timer(_ => OnRefreshTick(), null, RefreshInterval, RefreshInterval);
        }
    }

    private void StopPeriodicRefresh()
    {
        lock (_timersSync)
        {
            _refreshTimer?.Dispose();
            _refreshTimer = null;
        }
    }

    /// <summary>
    /// Latido del temporizador: se salta si la sección dejó de estar visible, si ya hay una lectura en curso o si
    /// el tick anterior todavía no terminó, y se marshala al hilo de interfaz como el refresco del Historial.
    /// </summary>
    private void OnRefreshTick()
    {
        if (!_isActive
            || Volatile.Read(ref _refreshInFlight) > 0
            || Interlocked.Exchange(ref _refreshTickPending, 1) != 0)
        {
            return;
        }

        RunOnUiContext(() => _ = RunAutomaticRefreshAsync());
    }

    private async Task RunAutomaticRefreshAsync()
    {
        try
        {
            if (!_isActive || Volatile.Read(ref _refreshInFlight) > 0)
            {
                return;
            }

            await RefreshCoreAsync(showBusy: false, skipWhenUnchanged: true).ConfigureAwait(true);
        }
        finally
        {
            Interlocked.Exchange(ref _refreshTickPending, 0);
        }
    }

    /// <summary>
    /// Relee las tres bitácoras del día seleccionado. Las lecturas no se solapan: la pedida a mano —o por el
    /// constructor, el cambio de día o el borrado— espera su turno y siempre lee; el tick automático
    /// (<paramref name="skipWhenUnchanged"/>) se salta el turno si ya hay una lectura en curso y no relee cuando
    /// los tres archivos tienen el mismo tamaño y la misma fecha de última escritura que la lectura anterior.
    /// </summary>
    private async Task RefreshCoreAsync(bool showBusy, bool skipWhenUnchanged)
    {
        if (skipWhenUnchanged)
        {
            if (!_readGate.Wait(0))
            {
                return;
            }
        }
        else
        {
            await _readGate.WaitAsync().ConfigureAwait(true);
        }

        Interlocked.Increment(ref _refreshInFlight);

        DateOnly day = SelectedDay;

        if (showBusy)
        {
            IsBusy = true;
        }

        try
        {
            // El nombre del archivo se resuelve por día y en segundo plano, como la lectura: a la interfaz no le toca
            // preguntarle al disco (§2.29, spec 0.30, regla 1).
            LogReadResult? read = await Task.Run(() =>
            {
                if (skipWhenUnchanged)
                {
                    AutomaticReadEntered?.Invoke();
                }

                IReadOnlyList<LogFileLocation> files = LogFileCatalog.All(_paths, day);
                LogFilesStamp stamp = LogFilesStamp.Of(day, files);

                if (skipWhenUnchanged && stamp == _lastStamp)
                {
                    return null;
                }

                return new LogReadResult(Read(files[0]), Read(files[1]), Read(files[2]), stamp);
            });

            // S149 (T96): un tick automático que termina de leer con la sección ya cerrada no toca la pantalla
            // —el refresco automático se detuvo en Deactivate— ni da por leída la huella: la lectura de entrada
            // de la próxima visita relee todo igual. Sin esta guarda, la vuelta que estaba en el aire publicaba
            // lo que se escribió después de salir y el panel se movía solo estando cerrado.
            if (skipWhenUnchanged && !_isActive)
            {
                return;
            }

            if (read is null)
            {
                return;
            }

            ExecutionLogText = string.Join(Environment.NewLine, read.Execution);
            ErrorLogText = string.Join(Environment.NewLine, read.Errors);
            InconsistencyLogText = string.Join(Environment.NewLine, read.Inconsistencies);
            ExecutionLineCount = read.Execution.Count;
            ErrorLineCount = read.Errors.Count;
            InconsistencyLineCount = read.Inconsistencies.Count;

            // S160: el aviso de un respaldo que no se pudo hacer no lo borra una lectura correcta; se va cuando la
            // bitácora se vacía bien o cuando otra lectura falla y lo reemplaza.
            if (!_clearFailureNotice)
            {
                ReadErrorText = string.Empty;
                HasReadError = false;
            }
            FileReads++;
            _lastStamp = read.Stamp;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ExecutionLogText = string.Empty;
            ErrorLogText = string.Empty;
            InconsistencyLogText = string.Empty;
            ExecutionLineCount = 0;
            ErrorLineCount = 0;
            InconsistencyLineCount = 0;
            _clearFailureNotice = false;
            ReadErrorText = $"No se pudo leer la bitácora del día: {exception.Message}";
            HasReadError = true;
            _lastStamp = default;
        }
        finally
        {
            IsBusy = false;
            Interlocked.Decrement(ref _refreshInFlight);
            _readGate.Release();
        }
    }

    /// <summary>Las últimas líneas de una bitácora del día, con el lector de siempre.</summary>
    private static IReadOnlyList<string> Read(LogFileLocation file) =>
        LogFileReader.ReadLastLines(file.Path, MaximumLinesPerLog);

    private void RunOnUiContext(Action action)
    {
        SynchronizationContext? context = _uiContext;

        if (context is not null && SynchronizationContext.Current != context)
        {
            context.Post(_ => action(), null);
            return;
        }

        action();
    }

    /// <summary>Lo que devolvió una lectura completa de las tres bitácoras y la huella con la que se leyó.</summary>
    private sealed record LogReadResult(
        IReadOnlyList<string> Execution,
        IReadOnlyList<string> Errors,
        IReadOnlyList<string> Inconsistencies,
        LogFilesStamp Stamp);

    /// <summary>Huella de las tres bitácoras de un día: cambia con el día o con cualquiera de los tres archivos.</summary>
    private readonly record struct LogFilesStamp(
        DateOnly Day,
        FileStamp Execution,
        FileStamp Errors,
        FileStamp Inconsistencies)
    {
        public static LogFilesStamp Of(DateOnly day, IReadOnlyList<LogFileLocation> files) =>
            new(
                day,
                FileStamp.Of(files[0].Path),
                FileStamp.Of(files[1].Path),
                FileStamp.Of(files[2].Path));
    }

    /// <summary>Huella barata de un archivo: si existe, cuánto mide y cuándo se escribió por última vez.</summary>
    private readonly record struct FileStamp(bool Exists, long Length, DateTime LastWriteUtc)
    {
        public static FileStamp Of(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return new FileStamp(false, 0, default);
                }

                FileInfo info = new(path);
                info.Refresh();

                return info.Exists
                    ? new FileStamp(true, info.Length, info.LastWriteTimeUtc)
                    : new FileStamp(false, 0, default);
            }
            catch (IOException)
            {
                return new FileStamp(false, 0, default);
            }
            catch (UnauthorizedAccessException)
            {
                return new FileStamp(false, 0, default);
            }
        }
    }
}
