using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;
using Wpf.Ui.Controls;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// T3 y Anexo F.10: la corrida que quedó en <c>EJECUTANDO</c> sin ningún proceso vivo. La pantalla la detecta al
/// leer el estado y ofrece las dos salidas que la regla ya describía: reanudar —validando las huellas de los dos
/// insumos— o cancelar, que deja el lote descartado como <c>CANCELADO_POR_ANALISTA</c>.
/// </summary>
/// <remarks>
/// <para>
/// Sin esta detección el lote quedaba en ejecución para siempre: el play no volvía y la única salida era abrir
/// SQLite a mano, que es justo lo que no se puede pedir.
/// </para>
/// <para>
/// La detección no reanuda ni cancela nada por su cuenta (Anexo F.7): sólo deja las dos acciones disponibles. La
/// reanudación es la misma validación de huellas que ya existía —<see cref="ExecutionViewModel.ResumeCommand"/>—,
/// así que el lote conserva lo que alcanzó a completar (Anexo F.6 y F.9).
/// </para>
/// <para>
/// Va aparte de <c>ExecutionViewModel.cs</c> y de <c>ExecutionViewModel.Cancel.cs</c> para que cada archivo siga
/// corto y se lea de arriba abajo, como pide S2.
/// </para>
/// </remarks>
public sealed partial class ExecutionViewModel
{
    private readonly IInterruptedExecutionService? _interrupted;

    /// <summary>La corrida interrumpida que la pantalla está ofreciendo resolver.</summary>
    private InterruptedExecution? _interruptedRun;

    /// <summary>La ejecución que esta pantalla tiene viva ahora mismo; nula cuando no hay ninguna.</summary>
    private int? _liveExecutionId;

    /// <summary>Hay una corrida que quedó en ejecución sin proceso vivo y hay que resolverla.</summary>
    [ObservableProperty]
    private bool _hasInterruptedExecution;

    /// <summary>Qué pasó, dónde se detuvo y cuáles son las dos salidas.</summary>
    [ObservableProperty]
    private string _interruptedExecutionText = string.Empty;

    /// <summary>Título de la tarjeta de la corrida interrumpida.</summary>
    public string InterruptedTitle => InterruptedNotices.Title;

    /// <summary>Las dos salidas se ofrecen mientras haya una corrida interrumpida y nada esté corriendo.</summary>
    public bool ShowsInterruptedActions => HasInterruptedExecution && !IsRunning && !IsBusy;

    /// <summary>Reanudar valida las huellas de los dos insumos y deja el lote listo (Anexo F.7 y F.9).</summary>
    public bool CanResumeInterrupted => ShowsInterruptedActions;

    /// <summary>Cancelar descarta el lote, igual que el botón de cancelar de una corrida viva (§2.27).</summary>
    public bool CanCancelInterrupted => ShowsInterruptedActions;

    /// <summary>Texto de la acción de reanudar.</summary>
    public string InterruptedResumeLabel => InterruptedNotices.ResumeLabel;

    /// <summary>Texto de la acción de cancelar.</summary>
    public string InterruptedCancelLabel => InterruptedNotices.CancelLabel;

    /// <summary>Qué hace cancelar sobre este lote.</summary>
    public string InterruptedCancelToolTip => InterruptedNotices.CancelToolTip;

    /// <summary>
    /// §2.27 reglas 2, 3 y 4 y Anexo F.10: pregunta primero en un modal y, sólo con la confirmación del analista,
    /// cierra la fase donde la corrida se detuvo y deja el lote descartado. Cerrar el modal no cambia nada.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCancelInterrupted))]
    private async Task CancelInterruptedAsync()
    {
        if (!CanCancelInterrupted || _disposed || _interrupted is null || _interruptedRun is not { } interrupted)
        {
            return;
        }

        if (_confirmationDialog is not null && !ConfirmInterruptedCancel(_confirmationDialog, interrupted))
        {
            return;
        }

        IsBusy = true;

        try
        {
            BatchOperationResult result = await _interrupted.CancelAsync(interrupted).ConfigureAwait(true);

            // §2.28 regla 9: cancelar no deja rastro usable tampoco cuando la corrida se interrumpió. Los PDFs de ese
            // lote se mueven a la carpeta de descartados y la PLANILLA vuelve a su ruta desde el respaldo de la
            // propia corrida. Va después de descartar el lote: si la cancelación no se guardó, no se mueve nada.
            string? discardOutcome = result.Succeeded
                ? await DiscardCancelledRunAsync(interrupted.BatchId, interrupted.ExecutionId, interrupted.BatchCode)
                    .ConfigureAwait(true)
                : null;

            // La pantalla se vuelve a leer pase lo que pase: si la cancelación no se guardó, tiene que seguir
            // ofreciendo las dos salidas en lugar de mostrar un lote que ya no está en ejecución.
            await RefreshAsync().ConfigureAwait(true);

            if (!result.Succeeded)
            {
                ShowNotice((
                    InterruptedNotices.CancelFailed(interrupted.BatchCode, result.Detail),
                    InfoBarSeverity.Error));

                Log.Error(
                    "Proceso desde Ejecución: no se pudo cancelar la corrida interrumpida del lote {Codigo} — {Motivo}",
                    interrupted.BatchCode,
                    result.Detail ?? result.Outcome.ToString());

                return;
            }

            string cancelled = InterruptedNotices.Cancelled(interrupted.BatchCode);

            ShowNotice((
                string.IsNullOrWhiteSpace(discardOutcome) ? cancelled : $"{cancelled} {discardOutcome}",
                InfoBarSeverity.Warning));

            Log.Information(
                "Proceso desde Ejecución: la corrida interrumpida del lote {Codigo} se canceló y el lote quedó " +
                "descartado; la fase {Fase} se cerró como cancelada",
                interrupted.BatchCode,
                interrupted.PhaseToClose?.ToString() ?? "sin fase que cerrar");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Vuelca la corrida interrumpida detectada en la pantalla. Nula significa que no hay nada que resolver: o no
    /// hay lote, o su ejecución no está en <c>EJECUTANDO</c>, o la corrida sigue viva en esta sesión.
    /// </summary>
    private void ApplyInterruptedExecution(InterruptedExecution? interrupted)
    {
        _interruptedRun = interrupted;
        HasInterruptedExecution = interrupted is not null;
        InterruptedExecutionText = interrupted is null ? string.Empty : InterruptedNotices.Detail(interrupted);
    }

    /// <summary>
    /// La corrida de esta pantalla quedó viva: mientras siga así, la base puede decir <c>EJECUTANDO</c> sin que
    /// haya nada que rescatar (Anexo F.7).
    /// </summary>
    private void MarkRunRunning(int executionId)
    {
        _liveExecutionId = executionId;
        _interrupted?.MarkRunning(executionId);
    }

    /// <summary>La corrida terminó, se canceló o falló: deja de contar como viva para la detección.</summary>
    private void MarkRunStopped()
    {
        if (_liveExecutionId is not int executionId)
        {
            return;
        }

        _liveExecutionId = null;
        _interrupted?.MarkStopped(executionId);
    }

    /// <summary>El modal dice qué se hace con el lote y que la aplicación no borra archivos, con las dos acciones nombradas.</summary>
    private static bool ConfirmInterruptedCancel(IConfirmationDialog dialog, InterruptedExecution interrupted) =>
        dialog.Confirm(
            InterruptedNotices.CancelConfirmationTitle,
            InterruptedNotices.CancelConfirmation(interrupted),
            InterruptedNotices.CancelConfirmLabel,
            InterruptedNotices.CancelDeclineLabel);

    /// <summary>Con la corrida interrumpida a la vista, el play, las dos salidas y su tooltip cambian juntos.</summary>
    partial void OnHasInterruptedExecutionChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowsInterruptedActions));
        OnPropertyChanged(nameof(CanResumeInterrupted));
        OnPropertyChanged(nameof(CanCancelInterrupted));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(StartToolTip));
        CancelInterruptedCommand.NotifyCanExecuteChanged();
        PrimaryIdleCommand.NotifyCanExecuteChanged();
        NotifyPrimaryActionChanged();
    }
}
