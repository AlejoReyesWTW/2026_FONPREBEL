using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Fase 4 —envío de correos por Outlook web— desde la pantalla Ejecución (T13, §2.30 y §3 Fase 4).
/// </summary>
/// <remarks>
/// <para>
/// Este archivo es la superficie de la fase 4 en el ViewModel: corre el servicio de envío en segundo plano,
/// registra la fase con el patrón de las demás y deja el estado de cada destinatario persistido para que T14 lo
/// muestre. La lista de progreso y el botón «Enviar correos» llegan con T14.
/// </para>
/// <para>
/// Sin correo activo configurado la fase no arranca y queda en cero (§2.30 r13). Un fallo no frena la tanda y una
/// sesión vencida detiene el envío con lo enviado confirmado y el resto pendiente (§2.30 r8 y r11). El punto de
/// control de cancelación es el mismo de la corrida (<see cref="StopsForCancelAsync"/>) y se consulta entre correo
/// y correo, nunca a mitad de un envío (§2.30 r12).
/// </para>
/// </remarks>
public sealed partial class ExecutionViewModel
{
    private readonly IEmailSendingService? _emailSender;
    private readonly IEmailSettingsStore? _emailSettings;

    /// <summary>
    /// B5: token de la tanda, enlazado a la parada pedida. Cancelarlo corta en el acto la espera de sesión o de
    /// doble factor, así la corrida termina sola aunque esté esperando en la ventana de Edge.
    /// </summary>
    private CancellationTokenSource? _stopWaitCancellation;

    /// <summary>Fase 4 — Correos: un correo individual por jubilado con su PDF adjunto.</summary>
    public RunPhaseItem EmailPhase { get; } = new(4, "Correos");

    /// <summary>Avance de la fase 4 en palabras: «3 de 10 correos».</summary>
    [ObservableProperty]
    private string _emailProgressText = string.Empty;

    /// <summary>Hay un avance de correos que mostrar: la fase 4 ya empezó a enviar.</summary>
    [ObservableProperty]
    private bool _hasEmailProgress;

    /// <summary>Resultado de la fase 4, en su propia línea.</summary>
    [ObservableProperty]
    private string _emailOutcomeText = string.Empty;

    /// <summary>La fase 4 dejó algo que decir: enviados, fallos, sesión vencida o falta de correo.</summary>
    [ObservableProperty]
    private bool _hasEmailOutcome;

    /// <summary>
    /// Fase 4: envía los correos del lote en segundo plano. Sin correo activo no arranca y la fase queda en cero
    /// (§2.30 r13); un fallo no frena la tanda y una sesión vencida detiene el lote reanudable (§2.30 r11).
    /// </summary>
    internal async Task<bool> SendEmailsAsync(bool retryFailed = false)
    {
        if (_disposed)
        {
            return false;
        }

        ResetEmailPhase();

        // §2.30 r13: sin correo activo la fase no arranca y queda en cero; no se envía nada.
        EmailSettings? settings = await ReadEmailSettingsAsync().ConfigureAwait(true);

        if (settings is null || string.IsNullOrWhiteSpace(settings.Account))
        {
            ShowEmailOutcome(EmailSendText.NotConfiguredLegend);
            Log.Information(
                "Proceso desde Ejecución: fase 4 no arranca — {Motivo:l}",
                EmailSendText.NotConfiguredLegend);

            return false;
        }

        if (_emailSender is null)
        {
            EmailPhase.Fail(EmailPhaseNotices.ToolsMissingDetail);
            ShowEmailOutcome(EmailPhaseNotices.ToolsMissingOutcome);
            Log.Warning("Proceso desde Ejecución: fase 4 no arranca — faltan las piezas del envío de correos");

            return false;
        }

        if (_batch is not { BatchId: int batchId } recorder)
        {
            EmailPhase.Fail(EmailPhaseNotices.NoBatchDetail);
            ShowEmailOutcome(EmailPhaseNotices.NoBatchOutcome);
            Log.Warning("Proceso desde Ejecución: fase 4 no arranca — la corrida no tiene lote registrado");

            return false;
        }

        EmailPhase.Begin();
        EnterPhase(4);
        await RefreshEmailRecipientsAsync(batchId).ConfigureAwait(true);

        if (await StopsForCancelAsync(4).ConfigureAwait(true))
        {
            return false;
        }

        int total = await CountAvailableEmailsAsync(batchId, retryFailed).ConfigureAwait(true);
        await RecordPhaseStartedAsync(4, total).ConfigureAwait(true);

        PhaseProgress writing = RunProgress.For(4);
        IsRunning = true;

        CancellationTokenSource stopWait = new();
        _stopWaitCancellation = stopWait;

        // S79/T27: el mes y el año del asunto y del cuerpo salen de la pestaña de la PLANILLA que se procesó.
        string? planillaSheet = await ReadSettingAsync(AppConfigurationKeys.PlanillaSheet).ConfigureAwait(true);

        try
        {
            EmailSendRunResult result = await Task.Run(
                    () => _emailSender.SendBatchAsync(
                        new EmailSendRequest(batchId, recorder.Code, planillaSheet, retryFailed),
                        EmailCheckpointAsync,
                        stopWait.Token),
                    CancellationToken.None)
                .ConfigureAwait(true);

            return await ApplyEmailResultAsync(writing, recorder.Code, batchId, total, result).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (IsCancelRequested)
        {
            // B5: la parada pedida canceló la espera de sesión o de doble factor; la tanda termina sola y la fase
            // y el lote se cierran como cancelados, igual que en el punto de control de entre correos.
            Log.Information(
                "Proceso desde Ejecución: la parada canceló la espera de sesión de Outlook y la tanda termina");

            await HonourPendingCancelAsync().ConfigureAwait(true);

            return false;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // B3: la pantalla y la bitácora reciben un texto seguro y el tipo de la excepción, no su mensaje.
            string detail = EmailPhaseNotices.UnexpectedOutcome;

            EmailPhase.Fail(detail);
            ShowEmailOutcome(detail);
            await RecordPhaseFailedAsync(4, "INESPERADO", detail, total).ConfigureAwait(true);
            await RefreshEmailSendStateAsync().ConfigureAwait(true);
            Log.Error(
                "Proceso desde Ejecución: la fase 4 se detuvo con un error no esperado ({Tipo})",
                exception.GetType().Name);

            return false;
        }
        finally
        {
            _stopWaitCancellation = null;
            stopWait.Dispose();
            await HonourPendingCancelAsync().ConfigureAwait(true);
            MarkRunStopped();
            EndRunStep();
        }
    }

    /// <summary>Deja la fase 4 como el primer día: sin avance, sin resultado y sin parte del anillo.</summary>
    private void ResetEmailPhase()
    {
        RunProgress.For(4).Reset();
        EmailPhase.Reset();
        EmailProgressText = string.Empty;
        HasEmailProgress = false;
        EmailOutcomeText = string.Empty;
        HasEmailOutcome = false;
        IsCancelRequested = false;
        _stopDiscardsChanges = true;
        _cancelHonoured = false;
        IsStopRequested = false;
    }

    /// <summary>Vuelca el resultado de la tanda en la fase 4, el lote y la bitácora.</summary>
    private async Task<bool> ApplyEmailResultAsync(
        PhaseProgress writing,
        string batchCode,
        int batchId,
        int total,
        EmailSendRunResult result)
    {
        switch (result.Outcome)
        {
            case EmailSendRunOutcome.Cancelled:
                // El punto de control ya atendió la cancelación; si no, se atiende acá sobre el último conteo.
                await StopsForCancelAsync(4, result.Processed, total).ConfigureAwait(true);

                if (!_cancelHonoured)
                {
                    await RefreshEmailRecipientsAsync(batchId).ConfigureAwait(true);
                }

                NotifySendEmailsChanged();

                return false;

            case EmailSendRunOutcome.StoppedBySession:
                writing.MarkClosed(PhaseSubprocess.Phase4PreparesMailingList);
                writing.MarkClosed(PhaseSubprocess.Phase4RecordsDeliveries);
                PublishEmailProgress(result.Sent, result.Available);
                EmailPhase.Fail(EmailPhaseNotices.StoppedBySession(result.Sent, result.Pending));
                ShowEmailOutcome(EmailPhaseNotices.StoppedBySession(result.Sent, result.Pending));
                await RecordPhaseFailedAsync(4, "SESION_CADUCADA", result.Message, total).ConfigureAwait(true);
                await RefreshEmailSendStateAsync().ConfigureAwait(true);
                Log.Warning(
                    "Proceso desde Ejecución: envío de correos detenido — lote {Lote:l}: {Motivo:l}",
                    batchCode,
                    result.Message);

                return false;

            case EmailSendRunOutcome.Completed:
                writing.MarkClosed(PhaseSubprocess.Phase4PreparesMailingList);
                writing.MarkClosed(PhaseSubprocess.Phase4SendsEmails);
                writing.MarkClosed(PhaseSubprocess.Phase4RecordsDeliveries);
                writing.MarkClosed(PhaseSubprocess.Phase4SkipsConfirmedOnResume);
                PublishEmailProgress(result.Sent, result.Available);
                LogStep(RunTrace.EmailsSent(result.Sent, result.Failed, result.Available));

                string detail = EmailPhaseNotices.Completed(result.Sent, result.Failed, result.Available);

                await RecordPhaseCompletedAsync(4, result.Processed, total).ConfigureAwait(true);
                writing.MarkFinished();
                EmailPhase.Complete(detail);
                ShowEmailOutcome(detail);
                await RefreshEmailRecipientsAsync(batchId).ConfigureAwait(true);

                // S145: el lote ya no se cierra acá. Lo cierra la fase 5, que corre siempre al terminar el envío;
                // mientras tanto el lote sigue abierto (LISTO) y la pantalla sabe si espera envío o no.
                _phaseThreeCompleted = await IsPhaseThreeCompletedAsync(batchId).ConfigureAwait(true);
                NotifySendEmailsChanged();

                return true;

            default:
                EmailPhase.Fail(result.Message);
                ShowEmailOutcome(result.Message);
                await RecordPhaseFailedAsync(4, "ENVIO", result.Message, total).ConfigureAwait(true);
                await RefreshEmailSendStateAsync().ConfigureAwait(true);
                Log.Warning("Proceso desde Ejecución: fase 4 detenida — {Motivo:l}", result.Message);

                return false;
        }
    }

    /// <summary>El avance de la fase 4: enviados sobre disponibles, como pide §3 Fase 4.</summary>
    private void PublishEmailProgress(int sent, int available)
    {
        EmailProgressText = EmailPhaseNotices.Progress(sent, available);
        HasEmailProgress = true;
    }

    /// <summary>
    /// §2.30 r12: punto de control de cancelación entre correo y correo. Usa el mismo punto de la corrida y, si
    /// la corrida se está ejecutando en segundo plano, vuelve al hilo de la interfaz para tocar la pantalla.
    /// </summary>
    private async Task<bool> EmailCheckpointAsync(int processed, int total)
    {
        if (!IsCancelRequested)
        {
            return false;
        }

        System.Windows.Threading.Dispatcher? dispatcher = System.Windows.Application.Current?.Dispatcher;

        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            return await dispatcher
                .InvokeAsync(() => StopsForCancelAsync(4, processed, total))
                .Task.Unwrap()
                .ConfigureAwait(true);
        }

        return await StopsForCancelAsync(4, processed, total).ConfigureAwait(true);
    }

    /// <summary>
    /// Correos del universo de la tanda: todos los disponibles con PDF generado y correo válido (§3 Fase 4 y
    /// S115) o, en el reintento (S86 y S114), sólo los FALLIDO e INCIERTO reintentables.
    /// </summary>
    private async Task<int> CountAvailableEmailsAsync(int batchId, bool retryFailed = false)
    {
        IReadOnlyList<BatchRecipient>? recipients = await ReadRecipientsAsync(batchId).ConfigureAwait(true);

        if (recipients is null)
        {
            return 0;
        }

        return retryFailed
            ? recipients.Count(IsRetryable)
            : recipients.Count(recipient =>
                recipient.PdfStatus == PdfStatus.GENERADO
                && RecipientProcessingPolicy.IsDeliverableEmail(recipient.Email));
    }

    /// <summary>
    /// S145: cada destinatario que sigue sin salir después del segundo intento queda dicho en la bitácora con la
    /// frase exacta y el motivo del fallo. Nunca se escribe la dirección de correo ni el asunto ni el cuerpo: al
    /// destinatario se lo nombra por su cédula, como el resto de la bitácora.
    /// </summary>
    private async Task LogSecondAttemptFailuresAsync(int batchId)
    {
        IReadOnlyList<BatchRecipient>? recipients = await ReadRecipientsAsync(batchId).ConfigureAwait(true);

        foreach (BatchRecipient recipient in (recipients ?? []).Where(IsRetryable))
        {
            string motivo = string.IsNullOrWhiteSpace(recipient.LastErrorMessage)
                ? "sin motivo registrado"
                : recipient.LastErrorMessage.Trim();

            LogStep($"Lote {_batch?.Code}: cédula {recipient.Cedula}: " +
                    $"{NotificationReportService.SecondAttemptNotSentPrefix} ({motivo}).");
        }
    }

    /// <summary>
    /// S114 y S145: la única regla de quién entra en la tanda de reintento —PDF generado, correo válido y envío
    /// FALLIDO o INCIERTO—. La usan el conteo de la tanda, el segundo intento automático, la frase de la bitácora y
    /// el botón de reintento, así que la selección no se repite en ningún otro sitio.
    /// </summary>
    private static bool IsRetryable(BatchRecipient recipient) =>
        recipient.PdfStatus == PdfStatus.GENERADO
        && RecipientProcessingPolicy.IsDeliverableEmail(recipient.Email)
        && recipient.SendStatus is SendStatus.FALLIDO or SendStatus.INCIERTO;

    /// <summary>Publica el resultado de la fase 4 en su propia línea, debajo del de la fase 3.</summary>
    private void ShowEmailOutcome(string outcome)
    {
        EmailOutcomeText = outcome;
        HasEmailOutcome = outcome.Length > 0;
    }

    /// <summary>Lee el correo activo; sin almacén o sin lectura válida no hay correo configurado.</summary>
    private async Task<EmailSettings?> ReadEmailSettingsAsync()
    {
        if (_emailSettings is null)
        {
            return null;
        }

        ConfigurationReadResult<EmailSettings> read = await _emailSettings.ReadAsync().ConfigureAwait(true);

        return read.Succeeded ? read.Value : null;
    }

    /// <summary>
    /// §2.30 r14: al terminar la fase 3 el lote queda abierto esperando el envío de correos, con su estado
    /// <see cref="BatchStatus.LISTO"/> —no terminal y no reanudable— para que la pantalla lo muestre pendiente del
    /// permiso siguiente sin confundirlo con una corrida interrumpida.
    /// </summary>
    private async Task KeepBatchOpenForSendingAsync()
    {
        if (_batch is not { } recorder)
        {
            return;
        }

        BatchOperationResult result = await recorder.MarkAwaitingSendingAsync().ConfigureAwait(true);

        if (!result.Succeeded)
        {
            Log.Warning(
                "Proceso desde Ejecución: el lote {Codigo} terminó la fase 3 pero no se pudo dejar abierto esperando el envío — {Motivo}",
                recorder.Code,
                result.Detail);

            return;
        }

        BatchStatusText = ExecutionLabels.BatchStatusLabel(BatchStatus.LISTO);
        BatchStatusColor = ExecutionLabels.BatchStatusColor(BatchStatus.LISTO);
        LogStep(RunTrace.EmailsPending(recorder.Code));
    }
}
