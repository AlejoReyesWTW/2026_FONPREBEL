using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Sección Conexiones (ficha V6, §2.14): dos tarjetas, una por servidor, cada una con su punto de estado,
/// los datos del último intento, el botón "Comprobar conexión" y su mini-log; arriba, el estado del
/// rechequeo automático con el intervalo vigente.
/// </summary>
/// <remarks>
/// La pantalla no comprueba nada por su cuenta: pide el resultado al monitor, que corre en segundo plano
/// y avisa desde otro hilo. El aviso se marshalea al hilo de interfaz, así que la ventana nunca se congela.
/// Mientras no haya comprobación real el punto queda gris y dice "Sin comprobar": nunca verde.
/// </remarks>
public sealed partial class ConnectionsViewModel : SectionViewModel, IDisposable
{
    private readonly IConnectionMonitor _monitor;
    private readonly Dispatcher? _dispatcher;
    private readonly IOutlookSessionService? _sessionService;
    private readonly Dictionary<string, ConnectionTargetViewModel> _targetsByKey = new(StringComparer.Ordinal);

    [ObservableProperty]
    private string _autoCheckText = string.Empty;

    [ObservableProperty]
    private string _lastReviewText = string.Empty;

    public ConnectionsViewModel(
        IConnectionMonitor monitor,
        IOutlookSessionRenewal? sessionRenewal = null,
        IOutlookSessionService? sessionService = null)
        : base(
            "connections",
            "Conexiones",
            "Dos comprobaciones independientes, archivos y correo, con su mini-log y su punto de estado. El rechequeo automático corre en segundo plano.")
    {
        ArgumentNullException.ThrowIfNull(monitor);

        _monitor = monitor;
        _sessionRenewal = sessionRenewal;
        _sessionService = sessionService;
        _dispatcher = System.Windows.Application.Current?.Dispatcher;

        // S180 (spec 0.73): mientras la aplicación espera el inicio de sesión manual en la ventana de Edge,
        // la tarjeta del correo lo dice en su mini-log, tanto si la espera nace del reingreso como del envío.
        if (_sessionService is not null)
        {
            _sessionService.StatusChanged += OnSessionStatusChanged;
        }

        foreach (ConnectionTargetSnapshot snapshot in monitor.Snapshots)
        {
            bool isFileHost = string.Equals(snapshot.TargetKey, ConnectionProbeKeys.Files, StringComparison.Ordinal);
            bool isEmailHost = string.Equals(snapshot.TargetKey, EmailTargetKey, StringComparison.Ordinal);

            ConnectionTargetViewModel target = new(
                snapshot.TargetKey,
                snapshot.TargetName,
                CheckAsync,
                isFileHost: isFileHost,
                renew: isEmailHost && _sessionRenewal is not null ? RenewEmailSessionAsync : null);

            _targetsByKey[snapshot.TargetKey] = target;
            Targets.Add(target);
        }

        monitor.Updated += OnMonitorUpdated;
        Refresh();
    }

    /// <summary>Tarjetas de la pantalla, en el orden en que se comprueban los destinos.</summary>
    public ObservableCollection<ConnectionTargetViewModel> Targets { get; } = new();

    /// <inheritdoc />
    public void Dispose()
    {
        _monitor.Updated -= OnMonitorUpdated;

        if (_sessionService is not null)
        {
            _sessionService.StatusChanged -= OnSessionStatusChanged;
        }
    }

    /// <summary>
    /// S180 (spec 0.73): el aviso del ingreso manual llega a la tarjeta del correo, marshaleado al hilo de la
    /// interfaz como el resto del estado del monitor.
    /// </summary>
    private void OnSessionStatusChanged(object? sender, OutlookSessionStatus status)
    {
        if (!string.Equals(status.Message, Application.Services.OutlookSessionService.ManualSignInWaitNotice, StringComparison.Ordinal))
        {
            return;
        }

        Dispatcher? dispatcher = _dispatcher;

        if (dispatcher is null || dispatcher.CheckAccess())
        {
            ReportWaitingForSignIn();

            return;
        }

        dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ReportWaitingForSignIn));
    }

    private void ReportWaitingForSignIn()
    {
        if (_targetsByKey.TryGetValue(EmailTargetKey, out ConnectionTargetViewModel? emailCard))
        {
            emailCard.ReportAdvisory(
                "Sesión de Outlook: esperando el inicio de sesión en la ventana de Edge con la cuenta configurada.");
        }
    }

    /// <summary>
    /// Limpia sólo lo que se ve en los mini-logs (§2.14). No toca los archivos de registro: esos los
    /// escribe la bitácora diaria y esta pantalla nunca los abre.
    /// </summary>
    [RelayCommand]
    private void ClearView()
    {
        foreach (ConnectionTargetViewModel target in Targets)
        {
            target.ClearView();
        }
    }

    /// <summary>Vuelve a pintar la pantalla desde el último estado del monitor.</summary>
    public void Refresh()
    {
        foreach (ConnectionTargetSnapshot snapshot in _monitor.Snapshots)
        {
            if (_targetsByKey.TryGetValue(snapshot.TargetKey, out ConnectionTargetViewModel? target))
            {
                target.Apply(snapshot);
            }
        }

        AutoCheckText = FormatAutoCheck(_monitor.Interval);
        LastReviewText = FormatLastReview(_monitor.LastCycleAtUtc);
    }

    private Task CheckAsync(string targetKey) => _monitor.CheckNowAsync(targetKey);

    private void OnMonitorUpdated(object? sender, EventArgs e)
    {
        Dispatcher? dispatcher = _dispatcher;

        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Refresh();

            return;
        }

        dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Refresh));
    }

    private static string FormatAutoCheck(TimeSpan? interval)
    {
        if (interval is not TimeSpan value)
        {
            return "Rechequeo automático: todavía sin intervalo leído de Configuración.";
        }

        int minutes = (int)Math.Round(value.TotalMinutes, MidpointRounding.AwayFromZero);
        string unit = minutes == 1 ? "minuto" : "minutos";

        return $"Rechequeo automático: activo cada {minutes} {unit}, en segundo plano.";
    }

    private static string FormatLastReview(DateTimeOffset? lastCycleAtUtc) =>
        lastCycleAtUtc is DateTimeOffset moment
            ? $"Última revisión automática: {moment.ToLocalTime():dd/MM/yyyy HH:mm:ss}."
            : "Última revisión automática: todavía no se ejecutó.";
}

/// <summary>
/// Rótulo del destino de los archivos en la tarjeta de Conexiones (S52 y S68): en la 1.0.0 las rutas son
/// locales, así que el destino dice que los archivos están en local.
/// </summary>
internal static class FileHostLabel
{
    /// <summary>Los archivos están en el equipo.</summary>
    public const string Local = "Archivos alojados en: local";
}

/// <summary>Textos y colores visibles de los estados de una conexión (§2.14, V6, S44).</summary>
internal static class ConnectionStatusText
{
    /// <summary>Estado sin comprobación real: nunca verde ni rojo.</summary>
    public const string Unknown = "Sin comprobar";

    /// <summary>Comprobación en curso.</summary>
    public const string Checking = "Comprobando…";

    /// <summary>Punto verde: el destino respondió.</summary>
    public const string Online = "Responde";

    /// <summary>Punto rojo: la comprobación se hizo y falló.</summary>
    public const string Offline = "No responde";

    private static readonly Brush UnknownBrush = CreateBrush(0x8A, 0x88, 0x86);
    private static readonly Brush CheckingBrush = CreateBrush(0x00, 0x78, 0xD4);
    private static readonly Brush OnlineBrush = CreateBrush(0x0F, 0x7B, 0x0F);
    private static readonly Brush OfflineBrush = CreateBrush(0xC4, 0x2B, 0x1C);

    /// <summary>Texto del estado.</summary>
    public static string For(ConnectionProbeStatus status) => status switch
    {
        ConnectionProbeStatus.Online => Online,
        ConnectionProbeStatus.Offline => Offline,
        ConnectionProbeStatus.Checking => Checking,
        _ => Unknown,
    };

    /// <summary>Color del punto de estado.</summary>
    public static Brush BrushFor(ConnectionProbeStatus status) => status switch
    {
        ConnectionProbeStatus.Online => OnlineBrush,
        ConnectionProbeStatus.Offline => OfflineBrush,
        ConnectionProbeStatus.Checking => CheckingBrush,
        _ => UnknownBrush,
    };

    private static Brush CreateBrush(byte red, byte green, byte blue)
    {
        SolidColorBrush brush = new(Color.FromRgb(red, green, blue));
        brush.Freeze();

        return brush;
    }
}

/// <summary>
/// Una tarjeta de la pantalla Conexiones: punto de estado, último intento con su duración, botón
/// "Comprobar conexión" y mini-log acotado de intentos.
/// </summary>
/// <remarks>
/// S52 (A63) y S68: la tarjeta de los archivos no se llama "servidor de archivos"; su rótulo dice que están
/// alojados en local y la vista muestra el ícono de carpeta. El ViewModel expone <see cref="IsLocalHosted"/> y
/// la vista decide el ícono sin que el ViewModel conozca tipos de la interfaz gráfica.
/// </remarks>
public sealed partial class ConnectionTargetViewModel : ObservableObject
{
    private readonly Func<string, Task> _check;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private bool _isLocalHosted;

    [ObservableProperty]
    private string _statusText = ConnectionStatusText.Unknown;

    [ObservableProperty]
    private Brush _statusBrush = ConnectionStatusText.BrushFor(ConnectionProbeStatus.Unknown);

    [ObservableProperty]
    private string _lastAttemptText = "Todavía no se comprobó desde que abrió la aplicación.";

    [ObservableProperty]
    private bool _isChecking;

    [ObservableProperty]
    private string _reasonText = string.Empty;

    [ObservableProperty]
    private bool _hasReason;

    private DateTimeOffset? _clearedThroughUtc;
    private DateTimeOffset? _newestShownUtc;

    /// <summary>S174: cuántos avisos propios de la tarjeta se conservan como máximo en el mini-log.</summary>
    private const int MaxAdvisories = 10;

    /// <summary>S174: avisos propios de la tarjeta (por ejemplo, el resultado del reingreso).</summary>
    private readonly List<string> _advisories = [];

    public ConnectionTargetViewModel(
        string targetKey,
        string targetName,
        Func<string, Task> check,
        bool isFileHost = false,
        Func<Task>? renew = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);
        ArgumentNullException.ThrowIfNull(check);

        TargetKey = targetKey;
        TargetName = targetName;
        IsFileHost = isFileHost;
        _check = check;
        _renew = renew;

        // S52 y S68: el destino de los archivos es local siempre en la 1.0.0.
        Title = isFileHost ? FileHostLabel.Local : targetName;
        IsLocalHosted = isFileHost;

        CheckCommand = new AsyncRelayCommand(() => _check(TargetKey));
        RenewCommand = new AsyncRelayCommand(RenewSessionAsync, () => CanRenew);
        LogLines.CollectionChanged += OnLogLinesChanged;
    }

    /// <summary>Clave del destino.</summary>
    public string TargetKey { get; }

    /// <summary>Nombre visible del destino tal como lo informa la sonda.</summary>
    public string TargetName { get; }

    /// <summary>Verdadero sólo para la tarjeta de los archivos: es la única con rótulo e ícono dinámicos.</summary>
    public bool IsFileHost { get; }

    /// <summary>Líneas del mini-log, del intento más viejo al más nuevo.</summary>
    public ObservableCollection<string> LogLines { get; } = new();

    /// <summary>Texto del mini-log cuando todavía no hay intentos.</summary>
    public string EmptyLogText => "Sin intentos todavía.";

    /// <summary>
    /// Las líneas del mini-log unidas en un solo texto: es lo que la pantalla muestra en el control
    /// copiable, así el analista puede seleccionar una línea en vez de copiar todo el mini-log.
    /// </summary>
    public string MiniLogText => string.Join(Environment.NewLine, LogLines);

    /// <summary>Botón "Comprobar conexión" de la tarjeta.</summary>
    public IAsyncRelayCommand CheckCommand { get; }

    /// <summary>
    /// Limpia el mini-log de la vista sin borrar nada en disco: recuerda hasta qué intento se ocultó, de
    /// modo que los intentos siguientes vuelven a aparecer y los ya vistos no regresan con el rechequeo.
    /// </summary>
    public void ClearView()
    {
        _clearedThroughUtc = _newestShownUtc;
        _newestShownUtc = null;
        _advisories.Clear();
        LogLines.Clear();
    }

    /// <summary>
    /// S174 (spec 0.67): deja en el mini-log un aviso propio de la tarjeta —el resultado del reingreso y,
    /// cuando la pantalla quedó sin reconocer, qué se vio en la ventana—. El aviso sobrevive al refresco
    /// del monitor y se limpia con «Limpiar la vista».
    /// </summary>
    public void ReportAdvisory(string message)
    {
        string line = $"{DateTimeOffset.Now:HH:mm:ss} · {message}";
        _advisories.Add(line);

        while (_advisories.Count > MaxAdvisories)
        {
            _advisories.RemoveAt(0);
        }

        LogLines.Add(line);
    }

    /// <summary>Vuelca el estado del monitor en la tarjeta.</summary>
    public void Apply(ConnectionTargetSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        ConnectionProbeStatus status = snapshot.Status;

        StatusText = ConnectionStatusText.For(status);
        StatusBrush = ConnectionStatusText.BrushFor(status);
        IsChecking = snapshot.IsChecking;
        LastAttemptText = FormatLastAttempt(snapshot.LastResult);
        ReasonText = snapshot.LastResult?.Reason ?? string.Empty;
        HasReason = !string.IsNullOrWhiteSpace(ReasonText);

        // S166: el aviso ámbar del reingreso sólo vive en la tarjeta del correo, cuando la cuenta registrada de
        // la sesión no es la configurada. No bloquea nada y se apaga sola cuando la sesión vuelve a coincidir.
        ShowsSessionRenewalNotice = !IsFileHost && snapshot.LastResult?.SessionAccountMismatch == true;

        ReplaceLog(snapshot.Entries);
    }

    private void OnLogLinesChanged(object? sender, NotifyCollectionChangedEventArgs eventArgs) =>
        OnPropertyChanged(nameof(MiniLogText));

    private void ReplaceLog(IReadOnlyList<ConnectionProbeResult> entries)
    {
        LogLines.Clear();
        _newestShownUtc = null;

        foreach (ConnectionProbeResult entry in entries)
        {
            // §2.14: lo que el analista ya limpió de la vista no vuelve con el siguiente rechequeo.
            if (_clearedThroughUtc is DateTimeOffset clearedThrough && entry.AttemptedAtUtc <= clearedThrough)
            {
                continue;
            }

            LogLines.Add(
                $"{entry.AttemptedAtUtc.ToLocalTime():HH:mm:ss} · {ConnectionStatusText.For(entry.Status)}: {entry.Message}");

            _newestShownUtc = entry.AttemptedAtUtc;
        }

        // S174: los avisos propios de la tarjeta (p. ej. el resultado del reingreso) sobreviven al refresco.
        foreach (string advisory in _advisories)
        {
            LogLines.Add(advisory);
        }
    }

    private static string FormatLastAttempt(ConnectionProbeResult? result)
    {
        if (result is null)
        {
            return "Todavía no se comprobó desde que abrió la aplicación.";
        }

        string moment = result.AttemptedAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss");
        string duration = result.DurationMilliseconds is long milliseconds
            ? $"{milliseconds} ms"
            : "sin duración medida";

        return $"Último intento: {moment} · {duration}.";
    }
}
