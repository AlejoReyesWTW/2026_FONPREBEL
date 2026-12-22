using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Sección Logs (V3): lee las tres bitácoras del día desde el archivo y las muestra sin salir de la
/// aplicación. La lectura ocurre en segundo plano, tolera archivos que todavía no existen y nunca
/// toca la base de datos (S17, S57).
/// </summary>
/// <remarks>
/// S160 (spec 0.57): la pantalla deja <b>elegir el día</b> —el selector de fecha carga los tres logs de ese día y,
/// si no tiene ninguno, la pantalla dice que no hay logs para cargar— y el botón azul «Volver a los logs de hoy»
/// devuelve la pantalla al día en curso. Antes de vaciar una bitácora se copia a la carpeta de respaldos del día.
/// </remarks>
public sealed partial class LogsViewModel : SectionViewModel
{
    /// <summary>Cantidad máxima de líneas que se leen de cada bitácora.</summary>
    /// <remarks>
    /// S17: la vista muestra lo más reciente. Se lee la cola del archivo y no el día completo, para que
    /// una bitácora larga no tape con historial viejo lo que acaba de pasar.
    /// </remarks>
    public const int MaximumLinesPerLog = 300;

    private readonly AppPaths _paths;

    /// <summary>El escritor de las bitácoras (§2.29, regla 5); nulo cuando la pantalla no puede vaciarlas.</summary>
    private readonly ILogFileWriter? _writer;

    /// <summary>La confirmación modal del vaciado (§2.29, spec 0.30, regla 4); nula cuando no se puede preguntar.</summary>
    private readonly IConfirmationDialog? _dialog;

    /// <summary>La copia de respaldo antes de vaciar (S160); nula cuando la pantalla no puede copiar.</summary>
    private readonly ILogBackupService? _backup;

    /// <summary>
    /// S160: verdadero mientras el aviso en pantalla es el del respaldo que no se pudo hacer. El refresco no lo
    /// borra: el analista tiene que alcanzar a leer que su bitácora no se vació.
    /// </summary>
    private bool _clearFailureNotice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedDayText))]
    private DateOnly _selectedDay;

    [ObservableProperty]
    private string _executionLogText = string.Empty;

    [ObservableProperty]
    private string _errorLogText = string.Empty;

    /// <summary>Contenido de la bitácora de incongruencias del día (S57).</summary>
    [ObservableProperty]
    private string _inconsistencyLogText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private int _executionLineCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private int _errorLineCount;

    /// <summary>Cantidad de líneas leídas de la bitácora de incongruencias (S57).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private int _inconsistencyLineCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _hasReadError;

    [ObservableProperty]
    private string _readErrorText = string.Empty;

    public LogsViewModel(
        AppPaths paths,
        ILogFileWriter? writer = null,
        IConfirmationDialog? dialog = null,
        ILogBackupService? backup = null)
        : base("logs", "Logs",
               "Tres paneles, ejecucion.log, errores.log e inconsistencias.log, con fecha, hora, nivel, lote, " +
               "ejecución, fase y resultado. Los logs van a archivo, nunca a la base.")
    {
        ArgumentNullException.ThrowIfNull(paths);

        _paths = paths;
        _writer = writer;
        _dialog = dialog;
        _backup = backup;
        _selectedDay = DateOnly.FromDateTime(DateTime.Today);

        RefreshCommand.Execute(null);
    }

    /// <summary>Día seleccionado en el formato de la carpeta de bitácoras.</summary>
    public string SelectedDayText => SelectedDay.ToString(AppPaths.DayFolderFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// S160: el día que muestra el selector de fecha de la pantalla. El selector de WPF trabaja con
    /// <see cref="DateTime"/> y el día de verdad es <see cref="SelectedDay"/>: esto es su cara para la vista.
    /// </summary>
    public DateTime? SelectedDate
    {
        get => SelectedDay.ToDateTime(TimeOnly.MinValue);
        set
        {
            if (value is DateTime picked)
            {
                SelectedDay = DateOnly.FromDateTime(picked);
            }
        }
    }

    /// <summary>
    /// Verdadero cuando el día elegido no tiene ninguna línea en las tres bitácoras y no hubo error de lectura: es
    /// cuando la pantalla dice «No hay logs para cargar» (S160).
    /// </summary>
    public bool IsEmpty =>
        !HasReadError && !IsBusy && ExecutionLineCount == 0 && ErrorLineCount == 0 && InconsistencyLineCount == 0;

    /// <summary>
    /// Vuelve a leer las tres bitácoras del día seleccionado; es el botón «Actualizar» y la lectura que hace la
    /// pantalla al entrar y —mientras está visible— cada dos segundos (S142, <c>LogsViewModel.Refresh.cs</c>).
    /// </summary>
    /// <remarks>
    /// El nombre del archivo se resuelve por día (§2.29, spec 0.30, regla 1): un día anterior se escribió con
    /// <c>ejecucion.log</c> y <c>errores.log</c>, y se lee de ahí. La ruta que se usa para leer es la misma que el
    /// botón Borrar vacía, así que la pantalla y el vaciado nunca apuntan a archivos distintos.
    /// </remarks>
    [RelayCommand]
    private Task RefreshAsync() => RefreshCoreAsync(showBusy: true, skipWhenUnchanged: false);

    partial void OnSelectedDayChanged(DateOnly value)
    {
        OnPropertyChanged(nameof(SelectedDate));
        RefreshCommand.Execute(null);
    }

    /// <summary>
    /// S160: el botón azul «Volver a los logs de hoy» devuelve la pantalla a las bitácoras del día en curso. Si ya
    /// está en hoy, relee igual, para que el botón siempre haga lo que dice.
    /// </summary>
    [RelayCommand]
    private void GoToToday()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);

        if (SelectedDay == today)
        {
            RefreshCommand.Execute(null);

            return;
        }

        SelectedDay = today;
    }

    /// <summary>Vacía sólo la bitácora de ejecución del día (§2.29, reglas 4 y 5).</summary>
    [RelayCommand]
    private Task ClearExecutionAsync() => ClearLogAsync(LogFileCatalog.Execution);

    /// <summary>Vacía sólo la bitácora de errores del día.</summary>
    [RelayCommand]
    private Task ClearErrorAsync() => ClearLogAsync(LogFileCatalog.Errors);

    /// <summary>Vacía sólo la bitácora de inconsistencias del día.</summary>
    [RelayCommand]
    private Task ClearInconsistencyAsync() => ClearLogAsync(LogFileCatalog.Inconsistencies);

    /// <summary>
    /// Pide confirmación y vacía sólo la bitácora pedida del día seleccionado (§2.29, spec 0.30, regla 4). El modal
    /// dice cuántas líneas se pierden —el archivo completo, no la cola que muestra el panel— y responder que no deja
    /// el archivo como estaba. El vaciado no borra el archivo por fuera mientras está abierto: se lo pide al escritor
    /// de la aplicación, que es el que lo tiene abierto.
    /// </summary>
    /// <remarks>
    /// Sin diálogo registrado —la pantalla armada sin interfaz, como en las verificaciones de la vista— el vaciado
    /// no pregunta: el modal es parte de la pantalla del producto, que siempre lo tiene.
    /// </remarks>
    private async Task ClearLogAsync(Func<AppPaths, DateOnly, LogFileLocation> locate)
    {
        if (_writer is null)
        {
            return;
        }

        DateOnly day = SelectedDay;
        LogFileLocation file = locate(_paths, day);
        int lines = await Task.Run(() => LogFileReader.CountLines(file.Path));

        if (_dialog is not null)
        {
            bool confirmed = _dialog.Confirm(
                LogsClearNotice.Title,
                LogsClearNotice.Message(file, day, lines),
                LogsClearNotice.ConfirmLabel,
                LogsClearNotice.DeclineLabel);

            if (!confirmed)
            {
                // Cerrar o rechazar el modal no toca el archivo: se vuelve a leer lo que hay, sin más.
                await RefreshAsync();

                return;
            }
        }

        // S160: antes de vaciar se respalda, y si el respaldo no se pudo hacer no se borra nada.
        if (lines > 0 && !await BackUpBeforeClearingAsync(file, day))
        {
            return;
        }

        try
        {
            await Task.Run(() => _writer.Clear(day, file.Name));

            _clearFailureNotice = false;
            HasReadError = false;
            ReadErrorText = string.Empty;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ReadErrorText = $"No se pudo vaciar la bitácora del día: {exception.Message}";
            HasReadError = true;

            return;
        }

        await RefreshAsync();
    }

    /// <summary>
    /// S160 (spec 0.57, §2.29 regla 3): el respaldo que va antes de vaciar, igual que el del Excel de insumos. La
    /// bitácora deja primero la constancia de a qué hora se pidió el borrado —para que la copia la contenga— y
    /// después el archivo se copia a la carpeta de respaldos del día con la hora en el nombre.
    /// </summary>
    /// <returns>
    /// Verdadero cuando ya se puede vaciar. Falso cuando algo falló: la pantalla ya muestra el motivo y el archivo
    /// quedó sin vaciar, porque es mejor un aviso que perder la evidencia.
    /// </returns>
    private async Task<bool> BackUpBeforeClearingAsync(LogFileLocation file, DateOnly day)
    {
        DateTime requestedAt = DateTime.Now;

        try
        {
            await Task.Run(() =>
            {
                // 1) La constancia de la hora, dentro del propio log y antes de copiar.
                LogClearTrace.Write(file.Path, file.Name, requestedAt);

                // 2) La copia, ya con el rastro adentro. Sin servicio de respaldo registrado —la pantalla armada
                // sin interfaz, como en las verificaciones de la vista— el vaciado sigue como siempre.
                if (_backup is not null)
                {
                    _backup.Backup(file.Path, day, requestedAt);
                }
            });
        }
        catch (Exception exception) when (
            exception is LogBackupException or IOException or UnauthorizedAccessException
                or ArgumentException or NotSupportedException)
        {
            _clearFailureNotice = true;
            ReadErrorText = $"No se pudo respaldar la bitácora del día: {exception.Message} No se borró nada.";
            HasReadError = true;

            return false;
        }

        return true;
    }
}
