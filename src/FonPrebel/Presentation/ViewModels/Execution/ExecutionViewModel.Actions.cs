using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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

    /// <summary>REANUDAR sólo se muestra si hay un lote interrumpido que pueda reanudarse (§2.18).</summary>
    public bool CanResume => IsResumeAvailable && !IsBusy;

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
}
