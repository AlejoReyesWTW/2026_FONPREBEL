using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// T14, S84 y S103 (§2.30 r4, r13 y §2.28 r2-r4): la leyenda de «sin correo», el aviso del doble factor y lo que
/// el play único necesita para saber si puede ofrecer el envío. El listado y el contador de «Envío de correos» se
/// retiraron de la pantalla: el seguimiento por persona se consulta en Historial y el estado real vive en la base.
/// </summary>
public sealed partial class ExecutionViewModel
{
    private readonly IOutlookSessionService? _outlookSession;
    private readonly IBatchStateQuery? _stateQuery;

    private bool _snapshotPhase3Completed;
    private bool _phaseThreeCompleted;
    private bool _hasSendableRecipients;
    private bool _hasRetryableFailed;
    private int _retryableFailedCount;
    private int _retryableUncertainCount;
    private bool _hasReattemptedUnsent;
    private bool _hasPendingSendable;
    private bool _batchCompleted;

    [ObservableProperty]
    private bool _hasActiveEmailConfigured;

    [ObservableProperty]
    private bool _showsTwoFactorNotice;

    /// <summary>Leyenda literal cuando no hay correo activo configurado (§2.9.3 r2, §2.28 r4).</summary>
    public bool ShowsMissingEmailLegend => !HasActiveEmailConfigured;

    /// <summary>Texto literal de la leyenda de «sin correo» (§2.9.3 r2).</summary>
    public string MissingEmailLegendText => EmailSettingsViewModel.MissingEmailLegend;

    /// <summary>
    /// §2.28 r3: el envío se puede ofrecer sin corrida en curso, con la fase 3 COMPLETADA, al menos un jubilado
    /// con PDF GENERADO y correo, y un correo activo configurado. Es la compuerta del play único cuando el lote
    /// espera el envío.
    /// </summary>
    public bool CanSendEmails => !_disposed
        && _batch is { BatchId: not null }
        && !IsRunning
        && !IsBatchRunning
        && _phaseThreeCompleted
        && _hasSendableRecipients
        && !_batchCompleted
        && HasActiveEmailConfigured;

    /// <summary>
    /// §2.28 r2: el lote cargado tiene la fase 3 COMPLETADA y espera el envío: el play único autoriza la fase 4.
    /// </summary>
    public bool IsAwaitingSend => _batch is { BatchId: not null }
        && !IsRunning
        && !IsBatchRunning
        && _phaseThreeCompleted
        && !_batchCompleted;

    /// <summary>
    /// §2.28 r2 (S86 y S114): la fase 4 terminó con destinatarios FALLIDO o INCIERTO reintentables (PDF generado
    /// y correo válido) y no quedan PENDIENTE enviables: el play ofrece una tanda nueva sólo con esos.
    /// </summary>
    public bool OffersRetryFailed => IsAwaitingSend
        && _hasRetryableFailed
        && !_hasPendingSendable;

    /// <summary>
    /// S116: quedan destinatarios sin enviar que ya tuvieron al menos un reintento (dos intentos registrados).
    /// La pantalla muestra la leyenda que ofrece terminar conservando los cambios o cancelar.
    /// </summary>
    public bool ShowsSecondAttemptNotice => IsAwaitingSend && _hasReattemptedUnsent;

    /// <summary>
    /// S145: el lote con el que trabajan la fase 4 y el botón de reintento: el de la corrida en curso o, cuando la
    /// corrida ya terminó, el que quedó retenido para el tercer intento y la regeneración de su informe.
    /// </summary>
    private RunBatchRecorder? LotForRetry => _batch ?? _finishedLot;

    /// <summary>
    /// S145: mensaje del segundo intento automático, el que se ve en la app mientras corre y el que resume la corrida:
    /// dice cuántos correos entran y avisa de que reenviar puede duplicar un correo que quizá ya salió.
    /// </summary>
    internal static string SecondAttemptStep(int failed, int uncertain) =>
        $"Segundo intento automático: se reintentan {RetryCounts(failed, uncertain)}; " +
        "reenviar puede duplicar un correo que quizá ya salió.";

    /// <summary>
    /// S145: rótulo y tooltip del botón de reintento —el tercer intento, tras el automático—: conserva el detalle de
    /// fallidos e inciertos y el aviso de que reenviar puede duplicar un correo que quizá ya salió.
    /// </summary>
    internal static string ThirdAttemptLegend(int failed, int uncertain) =>
        $"{ExecutionNotices.RetryFailedActionLegend}: {RetryCounts(failed, uncertain)}. " +
        "Reenviar puede duplicar un correo que quizá ya salió.";

    /// <summary>Recuento de la tanda: «1 fallido y 2 inciertos», «2 fallidos» o «1 incierto», sin ceros de sobra.</summary>
    private static string RetryCounts(int failed, int uncertain)
    {
        string failedText = $"{failed} {(failed == 1 ? "fallido" : "fallidos")}";
        string uncertainText = $"{uncertain} {(uncertain == 1 ? "incierto" : "inciertos")}";

        return failed > 0 && uncertain > 0
            ? $"{failedText} y {uncertainText}"
            : failed > 0 ? failedText : uncertainText;
    }

    /// <summary>
    /// §2.28: leyenda de una línea que dice qué autoriza el play en este momento. Con el lote esperando envío es
    /// «Enviar correos» o, si no se puede enviar, la leyenda que explica por qué. S145: el play ya no ofrece el
    /// reintento —lo hace su propio botón— ni el informe, que corre solo al terminar el envío.
    /// </summary>
    public string PrimaryActionLegend => IsNewRunOffered
        ? ExecutionNotices.NewRunActionLegend
        : ActionState == PrimaryActionState.Running
            ? ExecutionNotices.PauseActionLegend
            : IsAwaitingSend
                ? AwaitingSendLegend
                : ExecutionNotices.StartActionLegend;

    /// <summary>
    /// §2.28 r4: por qué el play no envía cuando el lote espera envío: sin correo activo manda la leyenda
    /// literal; con correo activo pero sin destinatarios enviables, la leyenda de que no hay nada que enviar.
    /// </summary>
    private string AwaitingSendLegend => CanSendEmails
        ? ExecutionNotices.SendEmailsActionLegend
        : !HasActiveEmailConfigured
            ? MissingEmailLegendText
            : EmailPhaseNotices.NoSendableRecipientsLegend;

    /// <summary>Nombre accesible del botón: es sólo un ícono, así que el lector de pantalla lee esto.</summary>
    public string PrimaryActionAutomationName => IsNewRunOffered
        ? ExecutionNotices.NewRunActionLegend
        : ActionState == PrimaryActionState.Running
            ? "Pedir que el proceso se detenga"
            : IsAwaitingSend
                ? ExecutionNotices.SendEmailsActionLegend
                : "Iniciar el proceso";

    /// <summary>Texto exacto del aviso del doble factor (§2.30 r4).</summary>
    public string TwoFactorNoticeText => OutlookSessionService.TwoFactorNotice;

    /// <summary>Se llama al construir la pantalla: escucha la sesión de Outlook y los avisos del envío.</summary>
    private void InitializeEmailScreen()
    {
        if (_outlookSession is not null)
        {
            _outlookSession.StatusChanged += OnOutlookStatusChanged;
            ApplyOutlookStatus(_outlookSession.Status);
        }
    }

    /// <summary>Se llama al cerrar la pantalla: suelta los dos avisos para no tocar una pantalla que ya no está.</summary>
    private void DisposeEmailScreen()
    {
        StopRunClockTimer();

        if (_outlookSession is not null)
        {
            _outlookSession.StatusChanged -= OnOutlookStatusChanged;
        }
    }

    /// <summary>Deja la pantalla del envío como al abrir la sección: sin lote ni destinatarios que ofrecer.</summary>
    private void ResetEmailSendScreen()
    {
        _snapshotPhase3Completed = false;
        _phaseThreeCompleted = false;
        _hasSendableRecipients = false;
        _hasRetryableFailed = false;
        _retryableFailedCount = 0;
        _retryableUncertainCount = 0;
        _hasReattemptedUnsent = false;
        _hasPendingSendable = false;
        _batchCompleted = false;
        HasActiveEmailConfigured = false;
        ApplyOutlookStatus(_outlookSession?.Status ?? OutlookSessionStatus.Idle);
        NotifySendEmailsChanged();
    }

    /// <summary>
    /// Relee del lote actual la fase 3, los destinatarios y el correo activo. Con los servicios reales es la
    /// única puerta por la que el botón y la lista se enteran de que el envío ya se puede ofrecer.
    /// </summary>
    private async Task RefreshEmailSendStateAsync()
    {
        int? batchId = LotForRetry?.BatchId;

        if (batchId is not int id)
        {
            _phaseThreeCompleted = false;
            _hasSendableRecipients = false;
            _hasRetryableFailed = false;
            _retryableFailedCount = 0;
            _retryableUncertainCount = 0;
            _hasReattemptedUnsent = false;
            _hasPendingSendable = false;
            HasActiveEmailConfigured = await ReadHasActiveEmailAsync().ConfigureAwait(true);
            NotifySendEmailsChanged();

            return;
        }

        _phaseThreeCompleted = await IsPhaseThreeCompletedAsync(id).ConfigureAwait(true);
        await RefreshEmailRecipientsAsync(id).ConfigureAwait(true);
        HasActiveEmailConfigured = await ReadHasActiveEmailAsync().ConfigureAwait(true);
        NotifySendEmailsChanged();
    }

    /// <summary>Vuelve a leer los destinatarios del lote y actualiza lo que la compuerta del play necesita.</summary>
    private async Task RefreshEmailRecipientsAsync(int batchId)
    {
        IReadOnlyList<BatchRecipient>? recipients = await ReadRecipientsAsync(batchId).ConfigureAwait(true);

        if (recipients is null)
        {
            _hasSendableRecipients = false;
            _hasRetryableFailed = false;
            _retryableFailedCount = 0;
            _retryableUncertainCount = 0;
            _hasReattemptedUnsent = false;
            _hasPendingSendable = false;
            NotifySendEmailsChanged();

            return;
        }

        ApplyEmailRecipients(recipients);
    }

    /// <summary>Lee los destinatarios con un contexto nuevo; es la misma fuente que el servicio escribe.</summary>
    private async Task<IReadOnlyList<BatchRecipient>?> ReadRecipientsAsync(int batchId)
    {
        if (_recipients is null)
        {
            return null;
        }

        BatchOperationResult<IReadOnlyList<BatchRecipient>> listed = await _recipients
            .ListAsync(batchId)
            .ConfigureAwait(false);

        return listed.Succeeded ? listed.Value : null;
    }

    /// <summary>
    /// Actualiza desde los destinatarios persistidos lo que decide si el play ofrece envío o reintento, cuántos
    /// fallidos e inciertos hay (S114) y si ya hubo un reintento sin poder enviar (S116).
    /// </summary>
    private void ApplyEmailRecipients(IReadOnlyList<BatchRecipient> recipients)
    {
        List<BatchRecipient> sendable = [.. recipients.Where(IsSendable)];

        _hasSendableRecipients = sendable.Count > 0;
        _retryableFailedCount = sendable.Count(recipient => recipient.SendStatus == SendStatus.FALLIDO);
        _retryableUncertainCount = sendable.Count(recipient => recipient.SendStatus == SendStatus.INCIERTO);
        _hasRetryableFailed = _retryableFailedCount + _retryableUncertainCount > 0;
        _hasPendingSendable = sendable.Any(recipient => recipient.SendStatus == SendStatus.PENDIENTE);
        _hasReattemptedUnsent = sendable.Any(recipient =>
            recipient.SendAttemptCount >= 2 && recipient.SendStatus != SendStatus.ENVIADO);
        NotifySendEmailsChanged();
    }

    /// <summary>Un destinatario es enviable con PDF GENERADO y correo válido (§3 Fase 4 y S115).</summary>
    private static bool IsSendable(BatchRecipient recipient) =>
        recipient.PdfStatus == PdfStatus.GENERADO && RecipientProcessingPolicy.IsDeliverableEmail(recipient.Email);

    /// <summary>
    /// §2.28 r3: la fase 3 está COMPLETADA en el lote persistido. El lote tiene que estar abierto esperando el
    /// envío (LISTO); un lote ya cerrado no ofrece el botón.
    /// </summary>
    private async Task<bool> IsPhaseThreeCompletedAsync(int batchId)
    {
        if (_stateQuery is not null)
        {
            BatchStateSnapshot? snapshot = await _stateQuery.GetBatchAsync(batchId).ConfigureAwait(true);

            if (snapshot is not null)
            {
                bool phase3 = snapshot.LastExecution?.Phases.Any(
                    phase => phase.Phase == 3 && phase.Status == PhaseStatus.COMPLETADA) ?? false;

                return snapshot.Status == BatchStatus.LISTO && phase3;
            }
        }

        return _snapshotPhase3Completed || PdfPhase.StateLabel == RunPhaseItem.DoneState;
    }

    /// <summary>Lee si hay un correo activo configurado; sin almacén o sin lectura válida, no hay.</summary>
    private async Task<bool> ReadHasActiveEmailAsync()
    {
        EmailSettings? settings = await ReadEmailSettingsAsync().ConfigureAwait(true);

        return settings is not null && !string.IsNullOrWhiteSpace(settings.Account);
    }

    /// <summary>§2.30 r4: el aviso del doble factor se muestra mientras la sesión lo pida y se va al volver a activa.</summary>
    private void OnOutlookStatusChanged(object? sender, OutlookSessionStatus status)
    {
        if (_disposed)
        {
            return;
        }

        System.Windows.Threading.Dispatcher? dispatcher = System.Windows.Application.Current?.Dispatcher;

        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(new Action(() => ApplyOutlookStatus(status)));

            return;
        }

        ApplyOutlookStatus(status);
    }

    private void ApplyOutlookStatus(OutlookSessionStatus status) =>
        ShowsTwoFactorNotice = status.Phase == OutlookSessionPhase.TwoFactorPending;

    /// <summary>Anuncia todo lo que depende de que el envío se pueda ofrecer y del play único que lo autoriza.</summary>
    private void NotifySendEmailsChanged()
    {
        OnPropertyChanged(nameof(CanSendEmails));
        OnPropertyChanged(nameof(ShowsMissingEmailLegend));
        OnPropertyChanged(nameof(ShowsSecondAttemptNotice));
        OnPropertyChanged(nameof(ShowsRetryFailedButton));
        OnPropertyChanged(nameof(CanRetryFailedSends));
        OnPropertyChanged(nameof(RetryFailedLegend));
        RetryFailedSendsCommand.NotifyCanExecuteChanged();
        NotifyStopActionsChanged();
        NotifyPrimaryActionChanged();
    }

    partial void OnHasActiveEmailConfiguredChanged(bool value) => NotifySendEmailsChanged();
}
