using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;
using Wpf.Ui.Controls;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// §2.27 (T2): cancelar una corrida en curso, con su modal de confirmación y el lote descartado como
/// <c>CANCELADO_POR_ANALISTA</c>.
/// </summary>
/// <remarks>
/// <para>
/// La cancelación sigue la misma regla que la pausa (§2.26): se pide desde la pantalla y se atiende **entre
/// pasos**, nunca dentro de la escritura de la PLANILLA ni de un PDF. El botón sólo pide; la corrida decide
/// dónde detenerse, y cuando se detiene cierra la fase en curso como cancelada y el lote con el estado que lo
/// descarta (§2.27 reglas 4 y 5).
/// </para>
/// <para>
/// Va aparte de <c>ExecutionViewModel.Actions.cs</c> y de <c>ExecutionViewModel.Run.cs</c> para que cada archivo
/// siga corto y se lea de arriba abajo, como pide S2.
/// </para>
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>Código con el que queda cerrada la fase que estaba en curso (§2.27 regla 4).</summary>
    internal const string CancelErrorCode = "CANCELADO_POR_ANALISTA";

    /// <summary>La fase que la corrida está haciendo: es la que se cierra como cancelada.</summary>
    private int _runningPhase;

    /// <summary>La cancelación pedida ya se atendió: la fase y el lote no se vuelven a tocar.</summary>
    private bool _cancelHonoured;

    /// <summary>
    /// §2.27 regla 1: el analista confirmó la cancelación y la corrida se detendrá en el próximo punto de
    /// control. Sólo lo enciende el modal de confirmación.
    /// </summary>
    [ObservableProperty]
    private bool _isCancelRequested;

    /// <summary>El botón de cancelar se muestra mientras hay una ejecución de verdad en curso (§2.27).</summary>
    /// <remarks>
    /// §2.27 regla 7 y B5: al confirmar, el botón ya no se puede volver a pulsar, pero sigue visible mientras la
    /// parada no se haya atendido de verdad. Ocultarlo antes dejaba la pantalla sin ninguna acción mientras la
    /// corrida todavía estaba esperando —por ejemplo, el doble factor de Outlook— y parecía colgada.
    /// </remarks>
    public bool ShowsCancelAction => IsRunning && !_cancelHonoured;

    /// <summary>El texto del botón, tal como lo ve el analista (§2.27: «Cancelar ejecución»).</summary>
    public string CancelActionText => ExecutionNotices.CancelActionLabel;

    /// <summary>
    /// CANCELAR sólo se habilita mientras la ejecución está en curso, la pantalla no está ocupada y la
    /// cancelación todavía no se pidió.
    /// </summary>
    public bool CanCancel => IsRunning && !IsBusy && !IsCancelRequested;

    /// <summary>Por qué está deshabilitado CANCELAR o qué hace cuando está habilitado.</summary>
    public string CancelToolTip => IsRunning
        ? ExecutionNotices.CancelExplanation
        : ExecutionNotices.CancelUnavailable;

    /// <summary>
    /// §2.28 reglas 1, 2 y 6: pregunta primero en un modal y sólo con la confirmación del analista pide la
    /// cancelación. Cerrar el modal sin confirmar deja la corrida exactamente como estaba, corriendo.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        if (!CanCancel || _disposed || IsCancelRequested || _confirmationDialog is null)
        {
            return;
        }

        if (!ConfirmCancelRun(_confirmationDialog))
        {
            return;
        }

        // §2.27 «Las dos paradas»: «Cancelar y deshacer» sí restaura la PLANILLA y mueve los PDFs a descartados.
        _stopDiscardsChanges = true;
        IsCancelRequested = true;

        // B5: si la tanda está esperando la sesión o el doble factor, la espera se corta en el acto.
        CancelEmailWaitOnStop();

        ShowNotice((ExecutionNotices.CancelRequestedNotice, InfoBarSeverity.Warning));
        CancelCommand.NotifyCanExecuteChanged();

        // §2.29 regla 3: el pedido del analista queda en la bitácora con el lote al que se refiere.
        Log.Information(
            "El analista confirmó cancelar la corrida — lote {Lote}; se detiene al terminar el paso en curso",
            string.IsNullOrWhiteSpace(_batch?.Code) ? "sin lote registrado" : _batch.Code);
    }

    /// <summary>El modal dice qué se hace y advierte que el lote en curso queda descartado (§2.27 regla 1).</summary>
    private static bool ConfirmCancelRun(IConfirmationDialog dialog) =>
        dialog.Confirm(
            ExecutionViewModel.CancelConfirmationTitle,
            ExecutionViewModel.CancelConfirmationMessage,
            ExecutionViewModel.CancelConfirmLabel,
            ExecutionViewModel.CancelDeclineLabel);

    /// <summary>
    /// Marca la fase que la corrida empieza a hacer: si el analista cancela, es la que se cierra como cancelada
    /// (§2.27 regla 4) y la que informa el conteo de lo que llegó a hacer.
    /// </summary>
    private void EnterPhase(int phase)
    {
        _runningPhase = phase;

        // §2.24 (0.25): desde que la corrida entra en la fase, su anillo y su estado son los de la corrida: un
        // refresco de la pantalla ya no puede reconstruirla desde la foto del lote.
        RunProgress.For(phase).MarkRan();
    }

    /// <summary>
    /// Punto de control de la cancelación (§2.27 regla 5): se consulta **entre pasos** y nunca dentro de la
    /// escritura de la PLANILLA ni de un PDF. Devuelve verdadero cuando la corrida debe detenerse.
    /// </summary>
    /// <param name="phase">Fase que estaba en curso cuando se pidió la cancelación.</param>
    /// <param name="processedCount">Lo que esa fase alcanzó a hacer antes de detenerse.</param>
    /// <param name="totalCount">El universo de esa fase, si se conoce.</param>
    private async Task<bool> StopsForCancelAsync(int phase, int processedCount = 0, int? totalCount = null)
    {
        if (!IsCancelRequested)
        {
            return false;
        }

        await HonourCancelAsync(phase, processedCount, totalCount).ConfigureAwait(true);

        return true;
    }

    /// <summary>
    /// Atiende la cancelación una sola vez: descarta los archivos y la PLANILLA que la corrida dejó (§2.28 regla 9),
    /// cierra la fase en curso como cancelada con su motivo, deja el lote en
    /// <see cref="BatchStatus.CANCELADO_POR_ANALISTA"/> y deja la pantalla lista para una corrida nueva (§2.27
    /// reglas 2, 3, 4 y 7).
    /// </summary>
    private async Task HonourCancelAsync(int phase, int processedCount = 0, int? totalCount = null)
    {
        if (_cancelHonoured)
        {
            return;
        }

        _cancelHonoured = true;
        IsStopRequested = false;
        OnPropertyChanged(nameof(ShowsCancelAction));
        OnPropertyChanged(nameof(ShowsStopHereAction));

        // El código se toma ahora: al cerrar el lote el registro de la corrida se suelta (§2.29 regla 3).
        string? batchCode = _batch?.Code;
        RunPhaseItem item = PhaseItem(phase);
        bool undoes = _stopDiscardsChanges;
        string reason = undoes ? ExecutionNotices.CancelReason : StopNotices.StopHereReason;

        item.Cancel(reason);
        RunProgress.For(phase).MarkFinished();

        await RecordPhaseCancelledAsync(phase, CancelErrorCode, reason, processedCount, totalCount)
            .ConfigureAwait(true);

        // §2.27 «Las dos paradas»: «Cancelar y deshacer» mueve PDFs y restaura la PLANILLA (§2.28 regla 9);
        // «Detener aquí» no toca ningún archivo ni llama al descarte. Va antes de cerrar el lote porque el descarte
        // necesita el identificador del lote, el de su ejecución y el código de la subcarpeta.
        string? discardOutcome = undoes
            ? await DiscardCancelledRunAsync().ConfigureAwait(true)
            : null;

        await CloseBatchAsCancelledByAnalystAsync(undoes, discardOutcome).ConfigureAwait(true);

        ShowNotice((undoes
            ? ExecutionNotices.CancelRequestedNotice
            : StopNotices.StopHereRequestedNotice, InfoBarSeverity.Warning));
        IsBatchRunning = false;

        Log.Information(
            "{Paso:l}",
            undoes
                ? RunTrace.Cancelled(batchCode, phase, processedCount, totalCount)
                : RunTrace.StoppedHere(batchCode, phase, processedCount, totalCount));
    }

    /// <summary>
    /// La cancelación confirmada cuando la corrida ya no tenía otro punto de control por delante se atiende al
    /// terminar el último paso, en lugar de quedar sin atender y dejar el lote diciendo que sigue corriendo.
    /// </summary>
    private async Task HonourPendingCancelAsync()
    {
        if (!IsCancelRequested || _cancelHonoured)
        {
            return;
        }

        await HonourCancelAsync(_runningPhase == 0 ? 1 : _runningPhase).ConfigureAwait(true);
    }

    /// <summary>
    /// Deja el lote de la corrida en <see cref="BatchStatus.CANCELADO_POR_ANALISTA"/>. Si el lote no se había
    /// abierto todavía no hay nada que descartar, y si la base no responde la pantalla no afirma que quedó
    /// guardado: dice el motivo. Lo que pasó con los archivos y con la PLANILLA se agrega al resultado.
    /// </summary>
    private async Task CloseBatchAsCancelledByAnalystAsync(bool undoes, string? discardOutcome = null)
    {
        if (_batch is null)
        {
            ShowRunResult(WithDiscard(
                undoes ? ExecutionNotices.CancelWithoutBatchOutcome : StopNotices.StopHereWithoutBatchOutcome,
                discardOutcome));

            return;
        }

        string code = _batch.Code;
        BatchOperationResult closed = await _batch.CloseAsCancelledByAnalystAsync().ConfigureAwait(true);

        if (!closed.Succeeded)
        {
            string detail = closed.Detail ?? "la base local no respondió";

            _batch = null;
            ShowRunResult(WithDiscard(
                undoes
                    ? ExecutionNotices.CancelNotRecorded(code, detail)
                    : StopNotices.StopHereNotRecorded(code, detail),
                discardOutcome));
            Log.Error("Proceso desde Ejecución: no se pudo dejar el lote {Codigo} cancelado — {Motivo}", code, detail);

            return;
        }

        // La base ya tiene el lote en CANCELADO_POR_ANALISTA: el registro de la corrida se suelta para que
        // ninguna escritura posterior lo toque (§2.27 regla 3).
        _batch = null;

        BatchStatusText = ExecutionLabels.BatchStatusLabel(BatchStatus.CANCELADO_POR_ANALISTA);
        BatchStatusColor = ExecutionLabels.BatchStatusColor(BatchStatus.CANCELADO_POR_ANALISTA);
        ShowRunResult(WithDiscard(
            undoes ? ExecutionNotices.CancelOutcome(code) : StopNotices.StopHereOutcome(code),
            discardOutcome));
    }

    /// <summary>Agrega al resultado de la cancelación lo que pasó con los archivos y con la PLANILLA.</summary>
    private static string WithDiscard(string outcome, string? discardOutcome) =>
        string.IsNullOrWhiteSpace(discardOutcome) ? outcome : $"{outcome} {discardOutcome}";

    /// <summary>La fila visible de la fase: es la que el analista ve cerrarse como cancelada.</summary>
    private RunPhaseItem PhaseItem(int phase) => phase switch
    {
        1 => ReadPhase,
        2 => CompletePhase,
        3 => PdfPhase,
        _ => EmailPhase,
    };

    /// <summary>La parada pedida cambia el tooltip y el nombre accesible de las dos acciones.</summary>
    partial void OnIsCancelRequestedChanged(bool value)
    {
        OnPropertyChanged(nameof(CancelToolTip));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(ShowsCancelAction));
        OnPropertyChanged(nameof(StopHereToolTip));
        OnPropertyChanged(nameof(CanStopHere));
        OnPropertyChanged(nameof(ShowsStopHereAction));
        CancelCommand.NotifyCanExecuteChanged();
        StopHereCommand.NotifyCanExecuteChanged();
    }
}
