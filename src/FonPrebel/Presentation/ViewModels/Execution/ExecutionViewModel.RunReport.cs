using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;
using Wpf.Ui.Controls;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Fase 5 —informe de notificaciones— desde la pantalla Ejecución (T66/S118 y T67/S119): con la fase 4 terminada
/// y sin correos pendientes por enviar o reintentar, el play ofrece «Generar informe de notificaciones»; al
/// pulsarlo corre la fase 5, registra su fila real y deja el lote COMPLETADO.
/// </summary>
/// <remarks>
/// Va aparte de <c>ExecutionViewModel.RunContext.cs</c> y de <c>ExecutionViewModel.RunEmail.cs</c> para que la
/// acción del play y el informe se lean en su propio archivo y cada uno quede dentro del tope de líneas (S2).
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>Leyenda, tooltip y nombre accesible del play cuando ofrece el informe de la fase 5.</summary>
    public const string ReportActionLegend = "Generar informe de notificaciones";

    private readonly INotificationReportService? _notificationReport;
    private bool _phaseFourCompleted;
    private bool _hasSendWorkRemaining;
    private bool _snapshotAdvancedBatch;

    /// <summary>Fase 5 — Informe: la fila visible del informe de notificaciones.</summary>
    public RunPhaseItem ReportPhase { get; } = new(5, "Informe");

    /// <summary>Resultado de la fase 5 en su propia línea.</summary>
    [ObservableProperty]
    private string _reportOutcomeText = string.Empty;

    /// <summary>La fase 5 dejó algo que decir: el archivo escrito o el registro sin carpeta de salida.</summary>
    [ObservableProperty]
    private bool _hasReportOutcome;

    /// <summary>
    /// S118: el lote ya pasó el arranque (fases 1-3 hechas esperando envío, o fase 4 terminada). El play no lo
    /// reinicia por su cuenta y el aviso de celdas llenas de la PLANILLA no lo bloquea.
    /// </summary>
    public bool HasAdvancedBatch =>
        _batch is { BatchId: not null }
        && (_snapshotAdvancedBatch || _phaseFourCompleted || _phaseThreeCompleted || _batchCompleted);

    /// <summary>
    /// S118(2): con la fase 4 terminada y sin correos pendientes por enviar o reintentar, el play ofrece el informe.
    /// </summary>
    public bool IsReportAvailable =>
        !_disposed
        && _phaseFourCompleted
        && !IsRunning
        && !IsBatchRunning
        && _batch is { BatchId: not null }
        && !_hasSendWorkRemaining;

    /// <summary>La acción del play puede generar el informe de la fase 5.</summary>
    public bool CanGenerateReport => IsReportAvailable;

    /// <summary>Leyenda visible del play: el informe cuando corresponde, la de siempre cuando no.</summary>
    public string PlayLegend => IsReportAvailable ? ReportActionLegend : PrimaryActionLegend;

    /// <summary>Nombre accesible del play: el informe cuando corresponde, el de siempre cuando no.</summary>
    public string PlayAutomationName => IsReportAvailable ? ReportActionLegend : PrimaryActionAutomationName;

    /// <summary>
    /// Relee del lote si la fase 4 terminó y si todavía quedan correos enviables sin confirmar. Se llama al
    /// refrescar la pantalla y al terminar una tanda de envío o reintento.
    /// </summary>
    internal async Task RefreshReportAvailabilityAsync()
    {
        if (_disposed)
        {
            return;
        }

        int? batchId = _batch?.BatchId;
        bool phaseFourCompleted = false;
        bool advancedSnapshot = false;

        if (batchId is int id)
        {
            if (_stateQuery is not null)
            {
                BatchStateSnapshot? snapshot = await _stateQuery.GetBatchAsync(id).ConfigureAwait(true);

                if (snapshot?.LastExecution is { } execution)
                {
                    phaseFourCompleted = execution.Phases.Any(
                        phase => phase.Phase == 4 && phase.Status == PhaseStatus.COMPLETADA);
                    advancedSnapshot = execution.Phases.Any(
                        phase => phase.Phase is 3 or 4 && phase.Status == PhaseStatus.COMPLETADA);
                }
            }

            if (!phaseFourCompleted)
            {
                phaseFourCompleted = EmailPhase.StateLabel == RunPhaseItem.DoneState
                    || (_lastExecution?.Phases.Any(
                        phase => phase.Phase == 4 && phase.Status == PhaseStatus.COMPLETADA) ?? false);
            }

            bool hasWork = await HasSendWorkRemainingAsync(id).ConfigureAwait(true);
            bool changed = _phaseFourCompleted != phaseFourCompleted
                || _hasSendWorkRemaining != hasWork
                || _snapshotAdvancedBatch != advancedSnapshot;

            _phaseFourCompleted = phaseFourCompleted;
            _hasSendWorkRemaining = hasWork;
            _snapshotAdvancedBatch = advancedSnapshot;

            if (changed)
            {
                NotifyReportStateChanged();
            }

            return;
        }

        bool hadState = _phaseFourCompleted || _hasSendWorkRemaining || _snapshotAdvancedBatch;

        _phaseFourCompleted = false;
        _hasSendWorkRemaining = false;
        _snapshotAdvancedBatch = false;

        if (hadState)
        {
            NotifyReportStateChanged();
        }
    }

    /// <summary>Vuelve el informe de la pantalla a su estado inicial al empezar una corrida nueva.</summary>
    private void ResetReportPhase()
    {
        ReportPhase.Reset();
        ReportOutcomeText = string.Empty;
        HasReportOutcome = false;
        _phaseFourCompleted = false;
        _hasSendWorkRemaining = false;
        _snapshotAdvancedBatch = false;
    }

    /// <summary>
    /// S118(3) y S119: corre la fase 5, arma las dos tablas con los destinatarios del lote, escribe el Excel en
    /// la subcarpeta del lote —o lo registra sin archivo si falta la carpeta de salida— y cierra la fase y el lote.
    /// </summary>
    private async Task GenerateReportAsync()
    {
        if (!IsReportAvailable || _disposed || _batch is not { BatchId: int batchId, Code: string batchCode } recorder)
        {
            return;
        }

        ReportPhase.Begin();
        EnterPhase(5);
        PhaseProgress writing = RunProgress.For(5);
        IsRunning = true;

        try
        {
            IReadOnlyList<BatchRecipient>? recipients = await ReadRecipientsAsync(batchId).ConfigureAwait(true);

            if (recipients is null)
            {
                const string noRecipientsDetail = "No se pudo leer la lista de destinatarios del lote: el informe no se generó.";
                await FailReportAsync(writing, "DESTINATARIOS", noRecipientsDetail, null).ConfigureAwait(true);

                return;
            }

            int total = recipients.Count;
            await RecordPhaseStartedAsync(5, total).ConfigureAwait(true);

            string? outputFolder = await ReadSettingAsync(AppConfigurationKeys.OutputFolder).ConfigureAwait(true);
            string? planillaSheet = await ReadSettingAsync(AppConfigurationKeys.PlanillaSheet).ConfigureAwait(true);
            EmailSendPeriod period = EmailSendText.PeriodFromSheet(planillaSheet, DateTime.Now);
            INotificationReportService service = ResolveNotificationReportService();

            // T80: las dos tablas se arman con lo que la pantalla ya leyó —destinatarios, período y carpeta—, así
            // que el anillo cierra su primera parte antes de escribir el Excel: mientras se escribe, la fase ya
            // muestra avance.
            writing.MarkClosed(PhaseSubprocess.Phase5BuildsReportTables);

            NotificationReportResult result;

            try
            {
                // S143: la carpeta del lote sale de la fecha de creación del lote —la misma de los PDFs y del
                // respaldo—, no de la hora en que se escribe el informe. El período sigue saliendo de la hoja.
                NotificationReportRequest request = new(
                    batchCode,
                    period.Year,
                    period.MonthNumber,
                    outputFolder,
                    recipients,
                    recorder.CreatedAtUtc,
                    DateTime.Now);

                result = await Task
                    .Run(() => service.Generate(request))
                    .ConfigureAwait(true);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                string writeDetail = $"No se pudo escribir el informe de notificaciones ({exception.GetType().Name}).";

                Log.Error(exception, "Proceso desde Ejecución: no se pudo escribir el informe de notificaciones");
                await FailReportAsync(writing, "INFORME", writeDetail, total).ConfigureAwait(true);

                return;
            }

            // T80: con el Excel escrito, la segunda parte de la fase 5 queda cerrada y sigue el cierre del lote.
            writing.MarkClosed(PhaseSubprocess.Phase5WritesReport);

            string? closeFailure = await CompleteBatchForReportAsync().ConfigureAwait(true);

            if (closeFailure is not null)
            {
                await FailReportAsync(writing, "CIERRE", closeFailure, total).ConfigureAwait(true);

                return;
            }

            writing.MarkClosed(PhaseSubprocess.Phase5ClosesBatch);
            await RecordPhaseCompletedAsync(5, total, total).ConfigureAwait(true);
            writing.MarkFinished();

            string outcome = result.Written && result.Path is not null
                ? $"Informe de notificaciones generado: {result.FileName}."
                : $"Informe de notificaciones registrado en el historial ({result.FileName}) sin escribir archivo: " +
                  "falta la carpeta de salida configurada.";

            ReportPhase.Complete(outcome);
            ShowReportOutcome(outcome);
            LogStep($"Fase 5 — informe de notificaciones del lote {batchCode}: {outcome}");
            Log.Information(
                "Proceso desde Ejecución: fase 5 completada para el lote {Codigo} — {Resultado:l}",
                batchCode,
                result.Written ? "archivo escrito" : "registrado sin archivo");

            // S131 (spec 0.46) y T77: el informe cierra el ciclo del lote, así que la pantalla lo suelta como las
            // dos paradas —el play vuelve a ofrecer «Iniciar proceso»— y los anillos vuelven a 0. El lote, su
            // resultado y su informe siguen enteros en la base y en «Historial y reportes».
            //
            // T80: la fase 5 ya está completa (100 %), pero la vista necesita su turno para pintar el anillo lleno
            // antes de que el ciclo se reinicie.
            await LetViewShowCompletedReportPhaseAsync().ConfigureAwait(true);
            ReleaseClosedLot();
        }
        finally
        {
            MarkRunStopped();
            IsRunning = false;
            await RefreshReportAvailabilityAsync().ConfigureAwait(true);
        }
    }

    private INotificationReportService ResolveNotificationReportService() =>
        _notificationReport ?? new NotificationReportService(new NotificationReportWorkbookWriter());

    /// <summary>
    /// S131 y T80: cede el turno para que la vista represente la fase 5 completa antes de reiniciar el ciclo. En la
    /// aplicación cede el turno al despachador de la interfaz, detrás de lo que se está pintando; sin interfaz
    /// —las pruebas— cede el turno al contexto actual, que es la misma frontera.
    /// </summary>
    /// <remarks>
    /// T80:ceder el turno no basta para que el anillo se **vea** llenado: el informe se escribe en menos de un
    /// segundo y el reinicio vendría justo detrás. Por eso se espera un instante breve antes de reiniciar, de
    /// modo que el analista llegue a ver la Fase 5 al 100 % antes de que el tablero se limpie.
    /// </remarks>
    private static async Task LetViewShowCompletedReportPhaseAsync()
    {
        if (SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext)
        {
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);

            await Task.Delay(ReportRingVisibleDelay).ConfigureAwait(true);

            return;
        }

        await Task.Yield();
        await Task.Delay(ReportRingVisibleDelay).ConfigureAwait(true);
    }

    /// <summary>Cuánto se deja ver el anillo de la Fase 5 antes de reiniciar el ciclo (T80).</summary>
    private static readonly TimeSpan ReportRingVisibleDelay = TimeSpan.FromMilliseconds(900);

    /// <summary>
    /// S131 (spec 0.46): deja el lote del informe fuera de la pantalla igual que las dos paradas del analista:
    /// deja de ser el lote actual —el play ofrece «Iniciar proceso»—, sus acciones se apagan y los anillos vuelven
    /// a 0. Nada se borra: el resultado y el informe quedan en la base y en «Historial y reportes».
    /// </summary>
    private void ReleaseClosedLot()
    {
        _batch = null;
        _batchCompleted = false;
        _phaseThreeCompleted = false;
        NotifySendEmailsChanged();
        NotifyReportStateChanged();
        ResetRunProgressAfterRun();
    }

    private async Task<bool> HasSendWorkRemainingAsync(int batchId)
    {
        if (_recipients is null)
        {
            return false;
        }

        BatchOperationResult<IReadOnlyList<BatchRecipient>> listed = await _recipients
            .ListAsync(batchId)
            .ConfigureAwait(true);

        return listed.Succeeded
            && listed.Value!.Any(recipient =>
                NotificationReportData.IsSendable(recipient) && recipient.SendStatus != SendStatus.ENVIADO);
    }

    private async Task FailReportAsync(PhaseProgress writing, string code, string detail, int? total)
    {
        ReportPhase.Fail(detail);
        ShowReportOutcome(detail);
        await RecordPhaseFailedAsync(5, code, detail, total).ConfigureAwait(true);
        Log.Warning("Proceso desde Ejecución: fase 5 detenida — {Motivo:l}", detail);
    }

    private async Task<string?> CompleteBatchForReportAsync()
    {
        if (_batch is not { } recorder)
        {
            return "La corrida no tiene lote registrado: no hay estado que guardar.";
        }

        if (_batchCompleted)
        {
            BatchStatusText = ExecutionLabels.BatchStatusLabel(BatchStatus.COMPLETADO);
            BatchStatusColor = ExecutionLabels.BatchStatusColor(BatchStatus.COMPLETADO);

            return null;
        }

        BatchOperationResult closed = await recorder.CloseAsCompletedAsync().ConfigureAwait(true);

        if (!closed.Succeeded)
        {
            return $"El informe quedó escrito, pero no se pudo cerrar el lote {recorder.Code} como completado: " +
                   $"{closed.Detail ?? "la base local no respondió"}";
        }

        _batchCompleted = true;
        _phaseThreeCompleted = false;
        BatchStatusText = ExecutionLabels.BatchStatusLabel(BatchStatus.COMPLETADO);
        BatchStatusColor = ExecutionLabels.BatchStatusColor(BatchStatus.COMPLETADO);
        Log.Information(
            "Proceso desde Ejecución: lote {Codigo} cerrado como COMPLETADO al terminar la fase 5",
            recorder.Code);

        return null;
    }

    private void ShowReportOutcome(string outcome)
    {
        ReportOutcomeText = outcome;
        HasReportOutcome = outcome.Length > 0;
    }

    /// <summary>El play, el habilitado de la acción y el aviso de PLANILLA dependen del estado del lote y del informe.</summary>
    private void NotifyReportStateChanged()
    {
        OnPropertyChanged(nameof(HasAdvancedBatch));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(StartToolTip));
        StartCommand.NotifyCanExecuteChanged();
        PrimaryIdleCommand.NotifyCanExecuteChanged();
        NotifyPrimaryActionChanged();
    }

    /// <summary>Avisa las propiedades del informe que la vista y el play leen.</summary>
    private void NotifyReportActionChanged()
    {
        OnPropertyChanged(nameof(IsReportAvailable));
        OnPropertyChanged(nameof(CanGenerateReport));
        OnPropertyChanged(nameof(PlayLegend));
        OnPropertyChanged(nameof(PlayAutomationName));
    }
}
