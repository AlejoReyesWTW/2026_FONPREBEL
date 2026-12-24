using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Fase 5 —informe de notificaciones— desde la pantalla Ejecución (T66/S118, T67/S119 y T92/S145): el informe se
/// genera siempre al terminar el envío —haya fallos o no—, después del segundo intento automático. El play ya no
/// ofrece «Generar informe de notificaciones»: lo corre la propia corrida.
/// </summary>
/// <remarks>
/// Va aparte de <c>ExecutionViewModel.RunContext.cs</c> y de <c>ExecutionViewModel.RunEmail.cs</c> para que la
/// acción del play y el informe se lean en su propio archivo y cada uno quede dentro del tope de líneas (S2).
/// </remarks>
public sealed partial class ExecutionViewModel
{
    private readonly INotificationReportService? _notificationReport;
    private bool _phaseFourCompleted;
    private bool _snapshotAdvancedBatch;

    /// <summary>S145: el lote ya quedó cerrado COMPLETADO por el informe; un regenerado no lo vuelve a cerrar.</summary>
    private bool _reportLotClosed;

    /// <summary>S145: la secuencia de la fase 4 y la fase 5 está corriendo; el indicador lo apaga su final.</summary>
    private bool _sequenceActive;

    /// <summary>S145: mensaje del segundo intento automático mientras corre; vacío en cualquier otro momento.</summary>
    private string _secondAttemptNote = string.Empty;

    /// <summary>Fase 5 — Informe: la fila visible del informe de notificaciones.</summary>
    public RunPhaseItem ReportPhase { get; } = new(5, "Informe");

    /// <summary>Resultado de la fase 5 en su propia línea.</summary>
    [ObservableProperty]
    private string _reportOutcomeText = string.Empty;

    /// <summary>La fase 5 dejó algo que decir: el archivo escrito o el motivo por el que no se generó.</summary>
    [ObservableProperty]
    private bool _hasReportOutcome;

    /// <summary>
    /// S118: el lote ya pasó el arranque (fases 1-3 hechas esperando envío, o fase 4 terminada). El play no lo
    /// reinicia por su cuenta y el aviso de celdas llenas de la PLANILLA no lo bloquea. S145: la corrida que ya
    /// terminó en esta pantalla no bloquea el play, que ofrece la ejecución nueva.
    /// </summary>
    public bool HasAdvancedBatch =>
        _batch is { BatchId: not null }
        && _finishedLot is null
        && (_snapshotAdvancedBatch || _phaseFourCompleted || _phaseThreeCompleted || _batchCompleted);

    /// <summary>Leyenda visible del play: la de siempre; el informe ya no se ofrece desde el play (S145).</summary>
    public string PlayLegend => PrimaryActionLegend;

    /// <summary>Nombre accesible del play: el de siempre; el informe ya no se ofrece desde el play (S145).</summary>
    public string PlayAutomationName => PrimaryActionAutomationName;

    /// <summary>Vuelve el informe de la pantalla a su estado inicial al empezar una corrida nueva.</summary>
    private void ResetReportPhase()
    {
        ReportPhase.Reset();
        ReportOutcomeText = string.Empty;
        HasReportOutcome = false;
        _phaseFourCompleted = false;
        _snapshotAdvancedBatch = false;
        _reportLotClosed = false;
    }

    /// <summary>
    /// S119 y S145: corre la fase 5 sobre el lote de la corrida. Primero arma las dos tablas —y sólo entonces cierra
    /// esa marca—, después escribe el Excel y al final cierra la fase y el lote. Cada marca cede el turno de pintado
    /// para que el analista vea la fase llenarse aunque dure décimas de segundo.
    /// </summary>
    private async Task GenerateReportAsync()
    {
        if (_disposed || _batch is not { BatchId: int batchId, Code: string batchCode } recorder)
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

            string? reportsFolder = await ReadSettingAsync(AppConfigurationKeys.ReportsFolder).ConfigureAwait(true);
            string? outputFolder = await ReadSettingAsync(AppConfigurationKeys.OutputFolder).ConfigureAwait(true);
            string? planillaSheet = await ReadSettingAsync(AppConfigurationKeys.PlanillaSheet).ConfigureAwait(true);
            EmailSendPeriod period = EmailSendText.PeriodFromSheet(planillaSheet, DateTime.Now);
            INotificationReportService service = ResolveNotificationReportService();
            EmailSettings? reportSender = await ReadEmailSettingsAsync().ConfigureAwait(true);

            // S163: la ruta configurada manda; sin ella el informe se genera igual en «Reportes» de la raíz de salida (o de la salida local) y la fase 5 no se bloquea.
            string? reportsRoot = BatchFolderResolver.ReportsRoot(
                reportsFolder,
                outputFolder,
                _paths is null ? null : Path.Combine(_paths.Root, FonPrebel.Infrastructure.FileStorage.AppPaths.SalidaFolderName));

            // S158: la carpeta del lote sale de la fecha de creación del lote, no de la hora en que se escribe el
            // informe. El período sigue saliendo de la hoja.
            NotificationReportRequest request = new(
                batchCode,
                period.Year,
                period.MonthNumber,
                reportsRoot,
                recipients,
                recorder.CreatedAtUtc,
                DateTime.Now,
                reportSender?.Account);

            NotificationReport? report = await BuildTablesAsync(service, request, writing, total).ConfigureAwait(true);

            if (report is null)
            {
                return;
            }

            NotificationReportResult? result = await WriteReportAsync(service, request, report, writing, total)
                .ConfigureAwait(true);

            if (result is null)
            {
                return;
            }

            string? closeFailure = await CompleteBatchForReportAsync().ConfigureAwait(true);

            if (closeFailure is not null)
            {
                await FailReportAsync(writing, "CIERRE", closeFailure, total).ConfigureAwait(true);

                return;
            }

            writing.MarkClosed(PhaseSubprocess.Phase5ClosesBatch);
            await RecordPhaseCompletedAsync(5, total, total).ConfigureAwait(true);
            writing.MarkFinished();
            await LetViewPaintMarkAsync().ConfigureAwait(true);

            string outcome = result.Written && result.Path is not null
                ? $"Informe de notificaciones generado: {result.FileName}."
                : result.Reason ?? "No se generó el informe de notificaciones.";

            ReportPhase.Complete(outcome);
            ShowReportOutcome(outcome);

            // S158 (§2.12.2): lo que pasó con el informe queda a la vista en la línea de resultado de la corrida.
            ShowRunResult(outcome);
            LogStep($"Fase 5 — informe de notificaciones del lote {batchCode}: {outcome}");
            Log.Information(
                "Proceso desde Ejecución: fase 5 completada para el lote {Codigo} — {Resultado:l}",
                batchCode,
                result.Written ? "archivo escrito" : "no se generó el informe");

            // S131 (spec 0.46) y T77: el informe cierra el ciclo del lote, así que la pantalla lo suelta como las
            // dos paradas —el play vuelve a ofrecer una ejecución nueva— y los anillos vuelven a 0. El lote queda
            // retenido para el botón de reintento (S145) y entero en la base y en «Historial y reportes».
            //
            // T80: la fase 5 ya está completa (100 %), pero la vista necesita su turno para pintar el anillo lleno
            // antes de que el ciclo se reinicie.
            await LetViewShowCompletedReportPhaseAsync().ConfigureAwait(true);
            ReleaseClosedLot();
        }
        finally
        {
            EndRunStep();
            await RefreshReportAvailabilityAsync().ConfigureAwait(true);
        }
    }

    /// <summary>
    /// S145: arma las dos tablas del informe y sólo entonces cierra su marca: mientras se arman, el paso en curso
    /// es el que dice «Arma las dos tablas del informe». Nulo cuando el armado falló y la fase ya quedó fallida.
    /// </summary>
    private async Task<NotificationReport?> BuildTablesAsync(
        INotificationReportService service,
        NotificationReportRequest request,
        PhaseProgress writing,
        int total)
    {
        try
        {
            NotificationReport report = await Task.Run(() => service.BuildTables(request)).ConfigureAwait(true);

            writing.MarkClosed(PhaseSubprocess.Phase5BuildsReportTables);
            await LetViewPaintMarkAsync().ConfigureAwait(true);

            return report;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Error(exception, "Proceso desde Ejecución: no se pudieron armar las tablas del informe");

            await FailReportAsync(
                    writing,
                    "INFORME",
                    $"No se pudo armar el informe de notificaciones ({exception.GetType().Name}).",
                    total)
                .ConfigureAwait(true);

            return null;
        }
    }

    /// <summary>S145: escribe el Excel del informe ya armado y cierra su marca. Nulo cuando la escritura falló.</summary>
    private async Task<NotificationReportResult?> WriteReportAsync(
        INotificationReportService service,
        NotificationReportRequest request,
        NotificationReport report,
        PhaseProgress writing,
        int total)
    {
        try
        {
            NotificationReportResult result = await Task
                .Run(() => service.WriteReport(request, report))
                .ConfigureAwait(true);

            writing.MarkClosed(PhaseSubprocess.Phase5WritesReport);
            await LetViewPaintMarkAsync().ConfigureAwait(true);

            return result;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Error(exception, "Proceso desde Ejecución: no se pudo escribir el informe de notificaciones");

            await FailReportAsync(
                    writing,
                    "INFORME",
                    $"No se pudo escribir el informe de notificaciones ({exception.GetType().Name}).",
                    total)
                .ConfigureAwait(true);

            return null;
        }
    }

    /// <summary>
    /// S145: cede el turno de pintado después de cada marca, para que el analista vea la transición de cada paso
    /// aunque la fase dure décimas de segundo. En la aplicación cede al despachador en prioridad de pintado; sin
    /// interfaz —las pruebas— cede al contexto actual, que es la misma frontera.
    /// </summary>
    private static async Task LetViewPaintMarkAsync()
    {
        if (SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext)
        {
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render);
            return;
        }

        await Task.Yield();
    }

    /// <summary>
    /// S145: la secuencia termina —con el informe generado o con un fallo— y el indicador de la corrida se apaga
    /// sólo cuando la secuencia entera terminó, no al final de cada paso.
    /// </summary>
    private void EndRunStep()
    {
        if (!_sequenceActive)
        {
            IsRunning = false;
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
    /// T80: ceder el turno no basta para que el anillo se **vea** llenado: el informe se escribe en menos de un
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
    /// S131 (spec 0.46): deja el lote del informe fuera de la pantalla igual que las dos paradas del analista: deja
    /// de ser el lote en curso —el play ofrece una ejecución nueva—, sus acciones se apagan y los anillos vuelven a
    /// 0. Nada se borra: el resultado y el informe quedan en la base y en «Historial y reportes». S145: el lote
    /// queda retenido para el botón de reintento, que es el tercer intento y regenera el informe.
    /// </summary>
    private void ReleaseClosedLot()
    {
        _finishedLot = _batch;
        _batch = null;
        _batchCompleted = false;
        _phaseThreeCompleted = false;
        NotifySendEmailsChanged();
        NotifyReportStateChanged();
        ResetRunProgressAfterRun();
    }

    private async Task FailReportAsync(PhaseProgress writing, string code, string detail, int? total)
    {
        ReportPhase.Fail(detail);
        ShowReportOutcome(detail);
        ShowRunResult(detail);
        await RecordPhaseFailedAsync(5, code, detail, total).ConfigureAwait(true);
        Log.Warning("Proceso desde Ejecución: fase 5 detenida — {Motivo:l}", detail);

        // S131 y S145: la corrida terminó aunque el informe no se haya podido cerrar; los anillos vuelven a 0 y el
        // play ofrece una ejecución nueva en lugar de quedar esperando una acción que ya no existe.
        ReleaseClosedLot();
    }

    private async Task<string?> CompleteBatchForReportAsync()
    {
        if (_batch is not { } recorder)
        {
            return "La corrida no tiene lote registrado: no hay estado que guardar.";
        }

        if (_batchCompleted || _reportLotClosed)
        {
            _reportLotClosed = true;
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

        _reportLotClosed = true;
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

    /// <summary>El play y el aviso de PLANILLA dependen del estado del lote y del informe.</summary>
    private void NotifyReportStateChanged()
    {
        OnPropertyChanged(nameof(HasAdvancedBatch));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(StartToolTip));
        StartCommand.NotifyCanExecuteChanged();
        PrimaryIdleCommand.NotifyCanExecuteChanged();
        NotifyPrimaryActionChanged();
    }
}
