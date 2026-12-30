using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.ComponentModel;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;
using Wpf.Ui.Controls;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Acciones de la pantalla Ejecución (ficha V1, §2.18): qué habilita cada botón, qué explica su tooltip y
/// qué hace cada uno cuando el analista lo pulsa.
/// </summary>
/// <remarks>
/// <para>
/// El gate del Anexo D se decide en <see cref="ExecutionViewModel.CanStart"/>; acá sólo se traduce a texto y
/// se atiende el clic. INICIAR corre las fases 1 y 2 desde esta pantalla (S51): está en
/// <c>ExecutionViewModel.Run.cs</c>. CANCELAR pide confirmación y detiene la corrida entre pasos: está en
/// <c>ExecutionViewModel.Cancel.cs</c> (§2.27).
/// </para>
/// <para>
/// REANUDAR sí hace trabajo real: valida la recuperación del lote interrumpido con
/// <see cref="FonPrebel.Application.Interfaces.IBatchResumeService"/> y deja el lote en el estado que decide
/// el servicio. No reanuda la ejecución.
/// </para>
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>Por qué está deshabilitado INICIAR, para el tooltip que se muestra también deshabilitado.</summary>
    public string StartToolTip => HasLockedInput
        ? LockedInputText
        : HasBlockingInputRoutes
            ? InputRoutesAlertText
            : HasFilledPolicyCells
                ? FilledPolicyCellsText
                : !_gate.IsConfigurationComplete
                    ? IncompleteConfigurationWarning
                    : HasInterruptedExecution
                        ? InterruptedNotices.StartBlockedByInterrupted(BatchCode)
                        : IsBatchRunning
                            ? ExecutionNotices.StartBlockedByRunning
                            : IsRunning
                                ? ExecutionNotices.StartRunning
                                : ExecutionNotices.StartReady;

    /// <summary>
    /// S145: el botón de reintento trabaja sobre el lote que la corrida acaba de terminar. Se adopta como lote
    /// actual para que la fase 4 y la fase 5 escriban sobre él, y el estado azul de «Nueva ejecución» se apaga
    /// mientras la corrida vuelve a estar en marcha.
    /// </summary>
    private void AdoptFinishedLot(RunBatchRecorder recorder)
    {
        if (_batch is not null)
        {
            return;
        }

        _batch = recorder;
        _finishedLot = null;
        _isNewRunOffered = false;
        _runWasActive = false;
        NotifyPrimaryActionChanged();
    }

    /// <summary>REANUDAR sólo se muestra si hay un lote interrumpido que pueda reanudarse (§2.18).</summary>
    public bool CanResume => IsResumeAvailable && !IsBusy;

    /// <summary>
    /// S145: el botón de reintento —con su flecha circular, debajo del play— sólo se muestra cuando quedan
    /// destinatarios reintentables (FALLIDO o INCIERTO) y no hay una corrida en marcha; sin nada que reintentar no
    /// queda un botón muerto en pantalla.
    /// </summary>
    public bool ShowsRetryFailedButton => !_disposed
        && !IsRunning
        && !IsBatchRunning
        && _hasRetryableFailed
        && LotForRetry is { BatchId: not null };

    /// <summary>S145: el tercer intento se puede pedir con el botón visible y un correo activo configurado.</summary>
    public bool CanRetryFailedSends => ShowsRetryFailedButton && HasActiveEmailConfigured;

    /// <summary>
    /// S145: rótulo y tooltip del botón de reintento: cuántos fallidos y cuántos inciertos entran y el aviso de que
    /// reenviar puede duplicar un correo que quizá ya salió. Sólo recuentos: ninguna dirección de correo.
    /// </summary>
    public string RetryFailedLegend => ThirdAttemptLegend(_retryableFailedCount, _retryableUncertainCount);

    /// <summary>
    /// S145: el reintento manual de la fase 4 es el tercer intento, con los mismos destinatarios FALLIDO e INCIERTO
    /// que tomó el segundo intento automático, y corre sobre el lote que la corrida terminó. Al terminar, el informe
    /// se regenera para que no quede viejo.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRetryFailedSends))]
    private async Task RetryFailedSendsAsync()
    {
        if (!CanRetryFailedSends || _disposed || LotForRetry is not { BatchId: not null })
        {
            return;
        }

        await SendEmailsAndReportAsync(retryFailed: true).ConfigureAwait(true);
    }

    /// <summary>Qué hace REANUDAR hoy: valida la recuperación; la continuación es del bloque B.</summary>
    public string ResumeToolTip => IsResumeAvailable
        ? ExecutionNotices.ResumeExplanation
        : ExecutionNotices.ResumeUnavailable;

    /// <summary>
    /// Valida la recuperación del lote interrumpido (Anexo F.7) y vuelve a leer el estado. No reanuda: la
    /// continuación del proceso es una acción del bloque B, así que acá sólo se deja el lote listo.
    /// </summary>
    [RelayCommand]
    private async Task ResumeAsync()
    {
        if (_disposed || _reader is not { CanValidateRecovery: true } reader)
        {
            return;
        }

        CancellationToken token = BeginLoad();
        IsBusy = true;

        try
        {
            ResumeRun run = await Task
                .Run(() => reader.ValidateThenLoadAsync(token), token)
                .ConfigureAwait(true);

            if (token.IsCancellationRequested)
            {
                return;
            }

            Apply(run.State);
            await RefreshEmailSendStateAsync().ConfigureAwait(true);
            ReadErrorText = string.Empty;
            HasReadError = false;

            (string notice, InfoBarSeverity severity) = ExecutionNotices.ResumeOutcome(run.Validation);

            ShowNotice((notice, severity));

            // §2.29 regla 3: «el usuario reanudó el proceso», con el lote y lo que dijo la recuperación.
            Log.Information("{Paso:l}", RunTrace.Resumed(run.Validation.BatchCode, notice));

            LastRefreshText = $"Recuperación validada a las {ExecutionLabels.Time(DateTime.Now)}.";
        }
        catch (OperationCanceledException)
        {
            // La vista se cerró o se pidió otro refresco: no se toca el aviso.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ReadErrorText = $"No se pudo validar la recuperación: {exception.Message}";
            HasReadError = true;
            HasNotice = false;
            Log.Error(exception, "No se pudo validar la recuperación del lote — {Motivo}", exception.Message);
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                IsBusy = false;
            }
        }
    }

    /// <summary>Publica el aviso de la última acción con su tono.</summary>
    private void ShowNotice((string Text, InfoBarSeverity Severity) notice)
    {
        NoticeSeverity = notice.Severity;
        NoticeText = notice.Text;
        HasNotice = notice.Text.Length > 0;
    }

    /// <summary>Cierra la ejecución del lote cargado con el estado terminal de la parada elegida.</summary>
    private Task<BatchOperationResult> CloseBatchWithStatusAsync(BatchStatus status) =>
        _batch is { ExecutionId: int executionId } && _batchService is not null
            ? _batchService.CloseExecutionAsync(executionId, status)
            : Task.FromResult(BatchOperationResult.Failed(
                BatchOutcome.ExecutionNotFound,
                "La corrida no tiene lote registrado: no hay estado que guardar."));

    /// <summary>Agrega al resultado de la parada lo que pasó con los archivos y con la PLANILLA.</summary>
    private static string WithDiscard(string outcome, string? discardOutcome) =>
        string.IsNullOrWhiteSpace(discardOutcome) ? outcome : $"{outcome} {discardOutcome}";

    /// <summary>Avisa a la vista todo lo que depende de las dos paradas.</summary>
    private void NotifyStopActionsChanged()
    {
        OnPropertyChanged(nameof(ShowsCancelAction));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CancelToolTip));
        OnPropertyChanged(nameof(ShowsStopHereAction));
        OnPropertyChanged(nameof(CanStopHere));
        OnPropertyChanged(nameof(StopHereToolTip));
        CancelCommand.NotifyCanExecuteChanged();
        StopHereCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Candado del temporizador de espera, que se toca desde el vigilante y desde la ventana.</summary>
    private readonly object _debounceSync = new();

    /// <summary>
    /// El contexto de la interfaz donde se creó la pantalla (nulo en las pruebas sin ventana): el aviso del
    /// vigilante llega en otro hilo y las propiedades de la pantalla se publican en el hilo que les corresponde.
    /// </summary>
    private readonly SynchronizationContext? _uiContext =
        SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext
            ? SynchronizationContext.Current
            : null;

    private Timer? _debounceTimer;

    /// <summary>
    /// S88: espera antes de volver a comprobar tras un aviso de cambio. Una ráfaga de eventos —Excel escribe en
    /// varios pasos y reemplaza el archivo— se convierte en una sola comprobación. Inyectable para las pruebas.
    /// </summary>
    internal TimeSpan StartChecksDebounce { get; set; } = TimeSpan.FromMilliseconds(350);

    /// <summary>S88: deja de vigilar y suelta el vigilante y el temporizador; se llama al salir de la sección.</summary>
    internal void StopWatchingStartChecks()
    {
        _watchingStartChecks = false;
        StopRunClockTimer();

        lock (_debounceSync)
        {
            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }

        DisposeInputWatchers();
    }

    /// <summary>
    /// S88: los archivos pueden haber cambiado —el vigilante los vio, o la ventana volvió a primer plano—. Programa
    /// una sola comprobación dentro de <see cref="StartChecksDebounce"/>; avisar de nuevo reinicia la espera.
    /// </summary>
    internal void NotifyInputsMayHaveChanged()
    {
        if (_disposed || _startProbe is null || !_watchingStartChecks || IsRunning)
        {
            return;
        }

        try
        {
            lock (_debounceSync)
            {
                if (!_watchingStartChecks)
                {
                    return;
                }

                _debounceTimer ??= new Timer(_ => OnStartChecksDebounceElapsed(), null, Timeout.Infinite, Timeout.Infinite);
                _debounceTimer.Change(StartChecksDebounce, Timeout.InfiniteTimeSpan);
            }
        }
        catch (ObjectDisposedException)
        {
            // La sección se cerró mientras se programaba el aviso: no hay nada que refrescar.
        }
    }

    private void OnStartChecksDebounceElapsed()
    {
        if (_disposed || IsRunning)
        {
            return;
        }

        try
        {
            SynchronizationContext? context = _uiContext;

            if (context is not null && SynchronizationContext.Current != context)
            {
                context.Post(_ => RunAutomaticRefresh(), null);

                return;
            }

            RunAutomaticRefresh();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Warning("Ejecución: no se pudo programar la comprobación de los insumos — {Motivo}", exception.Message);
        }
    }

    private void RunAutomaticRefresh() => _ = RefreshStartChecksAsync(CancellationToken.None);

    private bool _isNewRunOffered;
    private bool _runWasActive;
    private ExecutionPrimaryActionPresenter? _primaryPresenter;

    /// <summary>
    /// S134 (spec 0.47): terminada la corrida —informe, «Cancelar y deshacer» o «Detener aquí»— el play queda azul
    /// con «Nueva ejecución». Sobrevive al reinicio de los anillos y al refresco; se limpia al pulsarlo o al iniciar
    /// una corrida nueva.
    /// </summary>
    public bool IsNewRunOffered => _isNewRunOffered;

    /// <summary>Rótulo visible del play: «Nueva ejecución» cuando la corrida terminó; si no, el de siempre.</summary>
    public string PrimaryLegendText => _isNewRunOffered ? ExecutionNotices.NewRunActionLegend : PlayLegend;

    /// <summary>Nombre accesible del play: el de la nueva ejecución cuando la corrida terminó; si no, el de siempre.</summary>
    public string PrimaryAutomationLabel =>
        _isNewRunOffered ? ExecutionNotices.NewRunActionLegend : PlayAutomationName;

    /// <summary>S134: una fuente única para los valores que la vista enlaza del botón y de su leyenda.</summary>
    public ExecutionPrimaryActionPresenter PrimaryAction => _primaryPresenter ??= new ExecutionPrimaryActionPresenter(this);

    /// <summary>
    /// S134: pulsar «Nueva ejecución» no toca archivos ni el lote anterior: vuelve a comprobar la PLANILLA como al
    /// inicio de una corrida y deja el botón en verde habilitado o inactivo con el aviso de que está llena.
    /// </summary>
    private async Task AcceptNewRunAsync()
    {
        _isNewRunOffered = false;
        _runWasActive = false;
        NotifyPrimaryActionChanged();
        await RefreshStartChecksAsync().ConfigureAwait(true);
        NotifyPrimaryActionChanged();
    }

    /// <summary>
    /// S134: el único reinicio de los anillos es <c>ResetRunProgressAfterRun</c>, que reasigna <c>RunProgress</c>.
    /// Esa señal es la que enciende el estado azul; <c>ResetRun</c> limpia la marca antes de arrancar otra corrida.
    /// </summary>
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.PropertyName == nameof(RunProgress) && _runWasActive)
        {
            _runWasActive = false;
            _isNewRunOffered = true;
            NotifyPrimaryActionChanged();
        }
    }
}

/// <summary>
/// S134: los valores que la vista del play enlaza por sus nombres de siempre. Conserva los nombres de las
/// propiedades del ViewModel para no romper los enlaces existentes y publica el rótulo, el nombre accesible y el
/// color del estado «Nueva ejecución» desde un único punto del ViewModel.
/// </summary>
public sealed class ExecutionPrimaryActionPresenter : INotifyPropertyChanged
{
    private readonly ExecutionViewModel _owner;

    internal ExecutionPrimaryActionPresenter(ExecutionViewModel owner)
    {
        _owner = owner;
        _owner.PropertyChanged += (_, _) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public System.Windows.Input.ICommand PrimaryActionCommand => _owner.PrimaryActionCommand;

    public bool PrimaryActionIsEnabled => _owner.PrimaryActionIsEnabled;

    public string PrimaryActionToolTip => _owner.PrimaryActionToolTip;

    public string PlayLegend => _owner.PrimaryLegendText;

    public string PlayAutomationName => _owner.PrimaryAutomationLabel;

    public Wpf.Ui.Controls.SymbolRegular PrimaryActionSymbol => _owner.PrimaryActionSymbol;

    public ExecutionViewModel.PrimaryActionState ActionState => _owner.ActionState;

    public bool IsNewRunOffered => _owner.IsNewRunOffered;
}
