using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;
using Wpf.Ui.Controls;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// A77 (F1-5 y F2-9, §2.24.5 y §3): el registro del lote y de las horas de las fases 1 y 2 desde la pantalla
/// Ejecución, y la línea de la pantalla que muestra el lote activo con su identificador mientras corre.
/// </summary>
/// <remarks>
/// <para>
/// Sin los tres servicios de registro —lote, huellas y fases— la pantalla lee y escribe igual que antes y no
/// guarda nada: nunca inventa un lote ni cierra un subproceso que no hizo. Con ellos, cada fase queda en SQLite
/// con su hora de inicio, su hora de fin, su estado y el motivo cuando falla.
/// </para>
/// <para>
/// Va aparte de <c>ExecutionViewModel.Run.cs</c> para que el archivo del flujo quede corto y se lea de arriba
/// abajo, como pide S2.
/// </para>
/// </remarks>
public sealed partial class ExecutionViewModel
{
    private readonly IBatchService? _batchService;
    private readonly IInputFingerprintService? _fingerprints;
    private readonly IPhaseExecutionService? _phaseExecutions;

    /// <summary>El registro de la corrida en curso; nulo hasta que se abre el lote y al empezar otra corrida.</summary>
    private RunBatchRecorder? _batch;

    /// <summary>
    /// S145: el lote de la corrida que acaba de terminar. El play ya no lo conduce —ofrece una ejecución nueva— pero
    /// el botón de reintento lo necesita para el tercer intento y para regenerar su informe.
    /// </summary>
    private RunBatchRecorder? _finishedLot;

    /// <summary>
    /// S145: la corrida de la fase 4 y la fase 5, de principio a fin y sin que el analista pulse nada: envía, hace
    /// el segundo intento automático si quedaron correos FALLIDO o INCIERTO, deja dicho en la bitácora lo que sigue
    /// sin salir y genera el informe siempre. El reintento manual —el tercer intento— entra con
    /// <paramref name="retryFailed"/> y vuelve a generar el informe al terminar.
    /// </summary>
    private async Task SendEmailsAndReportAsync(bool retryFailed)
    {
        if (_disposed || (_batch ?? _finishedLot) is not { BatchId: int batchId } recorder)
        {
            return;
        }

        AdoptFinishedLot(recorder);
        _sequenceActive = true;
        IsRunning = true;

        try
        {
            if (!await SendEmailsAsync(retryFailed).ConfigureAwait(true))
            {
                return;
            }

            // S145: el segundo intento es automático, una sola vez y con el mismo conjunto que toma el botón manual.
            if (!retryFailed && await CountAvailableEmailsAsync(batchId, retryFailed: true).ConfigureAwait(true) > 0)
            {
                await AnnounceSecondAttemptAsync(batchId).ConfigureAwait(true);

                if (!await SendEmailsAsync(retryFailed: true).ConfigureAwait(true))
                {
                    return;
                }
            }

            await LogSecondAttemptFailuresAsync(batchId).ConfigureAwait(true);
            await GenerateReportAsync().ConfigureAwait(true);
        }
        finally
        {
            _sequenceActive = false;
            _secondAttemptNote = string.Empty;
            MarkRunStopped();
            IsRunning = false;
            NotifyCurrentStepChanged();
            await RefreshReportAvailabilityAsync().ConfigureAwait(true);
            await ReloadStateAfterRunAsync(keepTerminalHeader: false).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// S145: anuncia el segundo intento automático con el mensaje a la vista mientras corre —la fase 4 en curso— y
    /// en la bitácora. Nombra cuántos correos entran y avisa del duplicado; nunca escribe una dirección de correo.
    /// </summary>
    private async Task AnnounceSecondAttemptAsync(int batchId)
    {
        IReadOnlyList<BatchRecipient>? recipients = await ReadRecipientsAsync(batchId).ConfigureAwait(true);
        BatchRecipient[] retryable = [.. (recipients ?? []).Where(IsRetryable)];
        int failed = retryable.Count(recipient => recipient.SendStatus == SendStatus.FALLIDO);
        int uncertain = retryable.Count(recipient => recipient.SendStatus == SendStatus.INCIERTO);
        string note = SecondAttemptStep(failed, uncertain);

        _secondAttemptNote = note;
        NotifyCurrentStepChanged();
        ShowNotice((note, InfoBarSeverity.Warning));
        LogStep($"Lote {_batch?.Code}: segundo intento automático — se reintentan {retryable.Length} correos " +
                $"({failed} fallidos y {uncertain} inciertos); reenviar puede duplicar un correo que quizá ya salió.");
    }

    /// <summary>
    /// Abre el lote de la corrida con las filas ya contadas, registra las huellas de los dos insumos, arranca la
    /// fase 1 y deja el lote a la vista. Un lote que no se pudo abrir detiene la corrida antes de escribir.
    /// </summary>
    /// <returns>Verdadero cuando el lote quedó guardado y la pantalla muestra su identificador.</returns>
    private async Task<bool> OpenBatchAsync(RunSettings settings, int rows)
    {
        RunBatchRecorder? recorder = CreateRecorder();

        if (recorder is null)
        {
            return true;
        }

        var period = RunBatchRecorder.PeriodForBatch(settings.PlanillaSheet, settings.Period);
        string? failure = await recorder
            .OpenAsync(settings.BasePath, settings.PlanillaPath, rows, period)
            .ConfigureAwait(true);

        if (failure is not null)
        {
            string detail = ExecutionNotices.BatchNotRecordedDetail(failure);

            _batch = null;
            ReadPhase.Fail(detail);
            ShowRunResult(ExecutionNotices.BatchNotRecordedOutcome);
            Log.Error("Proceso desde Ejecución: no se pudo registrar el lote — {Motivo}", failure);

            return false;
        }

        _batch = recorder;
        ShowRunBatch(recorder);

        // T3: mientras esta corrida viva, su ejecución no es una corrida interrumpida aunque la base diga
        // EJECUTANDO (Anexo F.7).
        if (recorder.ExecutionId is int executionId)
        {
            MarkRunRunning(executionId);
        }

        Log.Information("{Paso:l}", RunTrace.BatchOpened(recorder.Code));

        return true;
    }

    /// <summary>Deja a la vista el lote que la corrida acaba de abrir, con su identificador (§2.18).</summary>
    private void ShowRunBatch(RunBatchRecorder recorder)
    {
        BatchCode = recorder.Code;
        PeriodText = ExecutionLabels.Period(recorder.Period.Year, recorder.Period.Month);
        BatchStatusText = ExecutionLabels.BatchStatusLabel(Domain.Enums.BatchStatus.EJECUTANDO);
        BatchStatusColor = ExecutionLabels.BatchStatusColor(Domain.Enums.BatchStatus.EJECUTANDO);
        StartedAtText = $"Inicio de la ejecución 1: {ExecutionLabels.Date(recorder.StartedAtUtc)}";
        ExecutionText = "Ejecución 1 de 1";
        HasBatch = true;

        OnPropertyChanged(nameof(ShowsEmptyState));
    }

    /// <summary>Una corrida nueva vuelve a la pantalla sin lote y sin registro: el anterior no se reusa.</summary>
    private void ClearRunBatch()
    {
        _batch = null;
        BatchCode = string.Empty;
        PeriodText = string.Empty;
        BatchStatusText = string.Empty;
        BatchStatusColor = ExecutionLabels.RunningColor;
        StartedAtText = string.Empty;
        ExecutionText = string.Empty;
        HasBatch = false;

        OnPropertyChanged(nameof(ShowsEmptyState));
    }

    /// <summary>Arranca la fila de la fase con su universo; sin lote abierto no hace nada.</summary>
    private async Task RecordPhaseStartedAsync(int phase, int? totalCount)
    {
        if (_batch is null)
        {
            return;
        }

        BatchOperationResult result = await _batch.StartPhaseAsync(phase, totalCount).ConfigureAwait(true);

        LogPhaseFailure(phase, result);
    }

    /// <summary>
    /// Cierra la fase con su avance y sus horas: la fase hizo su trabajo. Devuelve verdadero sólo cuando la fila
    /// quedó guardada, así el subproceso que deja registrado el lote se cierra cuando de verdad se registró.
    /// </summary>
    private async Task<bool> RecordPhaseCompletedAsync(int phase, int processedCount, int? totalCount)
    {
        // §2.24 (0.25): el desenlace de la fase se deja también en su anillo y en su tooltip, con el mismo valor
        // que se guarda en el lote. Va antes de la guarda: si la base no responde, la pantalla igual dice lo que
        // pasó, en lugar de quedarse con la foto anterior.
        RunProgress.For(phase).MarkRunOutcome(PhaseStatus.COMPLETADA);
        LogPhaseClosed(phase, PhaseStatus.COMPLETADA, processedCount, totalCount);

        if (_batch is null)
        {
            return false;
        }

        BatchOperationResult result = await _batch
            .CloseCompletedAsync(phase, processedCount, totalCount)
            .ConfigureAwait(true);

        LogPhaseFailure(phase, result);

        return result.Succeeded;
    }

    /// <summary>Cierra la fase sin afirmar que salió bien: el analista no la dejó terminar.</summary>
    private async Task<bool> RecordPhaseCancelledAsync(
        int phase,
        string errorCode,
        string reason,
        int processedCount,
        int? totalCount)
    {
        RunProgress.For(phase).MarkRunOutcome(PhaseStatus.CANCELADA);
        LogPhaseClosed(phase, PhaseStatus.CANCELADA, processedCount, totalCount);

        if (_batch is null)
        {
            return false;
        }

        BatchOperationResult result = await _batch
            .CloseCancelledAsync(phase, processedCount, totalCount, errorCode, reason)
            .ConfigureAwait(true);

        LogPhaseFailure(phase, result);

        return result.Succeeded;
    }

    /// <summary>
    /// §2.28 regla 10: guarda la ruta del respaldo que usó la escritura de la PLANILLA. Sin ese dato la
    /// cancelación no podría devolver el archivo a su lugar sin adivinar entre varios respaldos del mismo nombre.
    /// </summary>
    private async Task RecordPlanillaRestorePointAsync(string planillaPath, WorkbookBackupResult? backup)
    {
        if (_batch is null || backup is null)
        {
            return;
        }

        BatchOperationResult result = await _batch
            .RecordPlanillaRestorePointAsync(planillaPath, backup.Path)
            .ConfigureAwait(true);

        if (!result.Succeeded)
        {
            Log.Warning(
                "Proceso desde Ejecución: no se pudo guardar la ruta del respaldo de la PLANILLA — {Motivo}",
                result.Detail);
        }
    }

    /// <summary>Cierra la fase como fallida, con su código y su motivo: nunca queda diciendo que salió bien.</summary>
    private async Task<bool> RecordPhaseFailedAsync(
        int phase,
        string errorCode,
        string reason,
        int? totalCount = null)
    {
        RunProgress.For(phase).MarkRunOutcome(PhaseStatus.FALLIDA);
        LogPhaseClosed(phase, PhaseStatus.FALLIDA, 0, totalCount);

        if (_batch is null)
        {
            return false;
        }

        BatchOperationResult result = await _batch
            .CloseFailedAsync(phase, errorCode, reason, totalCount)
            .ConfigureAwait(true);

        LogPhaseFailure(phase, result);

        return result.Succeeded;
    }

    /// <summary>Un cierre rechazado no se tapa: queda en el log con la fase y el motivo.</summary>
    private static void LogPhaseFailure(int phase, BatchOperationResult result)
    {
        if (!result.Succeeded)
        {
            Log.Warning(
                "Proceso desde Ejecución: no se pudo guardar la fase {Fase} — {Motivo}",
                phase,
                result.Detail);
        }
    }

    /// <summary>
    /// §2.29 regla 2: un paso del recorrido va a <c>ejecucion.log</c> con el lote de la corrida, para que el
    /// analista pueda seguir la corrida por su código. Sin lote abierto la línea se escribe igual.
    /// </summary>
    private void LogStep(string text) => RunLogger().Information("{Paso:l}", text);

    /// <summary>§2.29 regla 2: el cierre de una fase, con su resultado y lo que alcanzó a procesar.</summary>
    private void LogPhaseClosed(int phase, PhaseStatus status, int processed, int? total) =>
        RunLogger()
            .ForContext(LogPropertyNames.Fase, phase)
            .ForContext(LogPropertyNames.Resultado, status.ToString())
            .Information("{Paso:l}", RunTrace.PhaseClosed(phase, status, processed, total));

    /// <summary>La bitácora de la corrida: la global, con el lote de esta corrida cuando ya está abierto.</summary>
    private Serilog.ILogger RunLogger() =>
        _batch?.Code is { Length: > 0 } code
            ? Log.ForContext(LogPropertyNames.Lote, code)
            : Log.Logger;

    private RunBatchRecorder? CreateRecorder() =>
        _batchService is null || _fingerprints is null || _phaseExecutions is null
            ? null
            : new RunBatchRecorder(_batchService, _fingerprints, _phaseExecutions);

    /// <summary>
    /// §2.30 r14: con la aplicación recién abierta, el lote abierto esperando el envío ya tiene su ejecución en la
    /// base. El registro se ata a ese lote para que la fase 4 escriba su fase y lo cierre al terminar.
    /// </summary>
    private RunBatchRecorder? CreateLoadedRecorder(BatchStateSnapshot? batch)
    {
        if (batch?.LastExecution is not { } last
            || _batchService is null
            || _fingerprints is null
            || _phaseExecutions is null)
        {
            return null;
        }

        return RunBatchRecorder.Attach(
            _batchService,
            _fingerprints,
            _phaseExecutions,
            batch.BatchId,
            last.ExecutionId,
            batch.Code,
            new DateTime(batch.PeriodYear, batch.PeriodMonth, 1),
            batch.CreatedAtUtc,
            last.StartedAtUtc);
    }

    /// <summary>
    /// Abre una hoja de la fase 1 y cierra el subproceso que la da por revisada. Un libro que no se puede abrir
    /// detiene la fase con el motivo: el subproceso queda sin cerrar y no se escribe nada.
    /// </summary>
    private async Task<WorkbookSheet?> ReadInputSheetAsync(
        RunTools tools,
        string path,
        string sheetName,
        PhaseSubprocess reviewed)
    {
        try
        {
            WorkbookSheet sheet = await Task
                .Run(() => tools.Workbooks.ReadSheet(path, sheetName))
                .ConfigureAwait(true);

            RunProgress.For(1).MarkClosed(reviewed);

            return sheet;
        }
        catch (WorkbookReadException error)
        {
            ReadPhase.Fail(ExecutionNotices.ReadFailed(error.Message));
            ShowRunResult(ExecutionNotices.ReadFailedOutcome(error.Message));

            // §2.29 regla 5: la excepción de verdad va a errores.log con su tipo, su mensaje y dónde ocurrió, y
            // nombra el archivo o la hoja que no apareció.
            Log.Error(error, "No se pudo leer un libro de la fase 1 — {Motivo}", error.Message);

            return null;
        }
    }
}
