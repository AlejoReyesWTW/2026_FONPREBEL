using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// T14 y S84 (§2.30 r4, r10, r13 y §2.28 r2-r4): la leyenda de «sin correo», el aviso del doble factor y la
/// lista de progreso del envío. El botón «Enviar correos» aparte ya no existe: el play único es el que envía y
/// su leyenda lo dice (ver <c>ExecutionViewModel.RunContext.cs</c>). La lista y el contador se leen del mismo
/// dato persistido que escribe el servicio de envío, y se refrescan con cada aviso de cambio de estado.
/// </summary>
public sealed partial class ExecutionViewModel
{
    private readonly IOutlookSessionService? _outlookSession;
    private readonly IBatchStateQuery? _stateQuery;

    private int? _emailRosterBatchId;
    private bool _snapshotPhase3Completed;
    private bool _phaseThreeCompleted;
    private bool _hasSendableRecipients;
    private bool _hasRetryableFailed;
    private bool _hasPendingSendable;
    private bool _batchCompleted;

    [ObservableProperty]
    private bool _hasActiveEmailConfigured;

    [ObservableProperty]
    private bool _showsTwoFactorNotice;

    [ObservableProperty]
    private int _emailSentCount;

    [ObservableProperty]
    private int _emailPendingCount;

    [ObservableProperty]
    private string _emailCounterText = string.Empty;

    /// <summary>Una fila por jubilado del lote con su estado visible (§2.30 r10).</summary>
    public ObservableCollection<EmailProgressRow> EmailProgressRows { get; } = new();

    /// <summary>
    /// S98: hay listado de correos que mostrar. Vacío —apenas se abre la sección o tras una parada del analista—
    /// el panel oculta el contador y las filas en lugar de dejar un listado a medias.
    /// </summary>
    [ObservableProperty]
    private bool _hasEmailRoster;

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
    /// §2.28 r2 (S86): la fase 4 terminó con destinatarios FALLIDO reintentables (PDF generado y correo) y no
    /// quedan PENDIENTE enviables: el play ofrece una tanda nueva sólo con esos FALLIDO.
    /// </summary>
    public bool OffersRetryFailed => IsAwaitingSend
        && _hasRetryableFailed
        && !_hasPendingSendable;

    /// <summary>
    /// §2.28: leyenda de una línea que dice qué autoriza el play en este momento. Con el lote esperando envío es
    /// «Enviar correos» o, si no se puede enviar, la leyenda que explica por qué.
    /// </summary>
    public string PrimaryActionLegend => ActionState == PrimaryActionState.Running
        ? ExecutionNotices.PauseActionLegend
        : IsAwaitingSend
            ? AwaitingSendLegend
            : ExecutionNotices.StartActionLegend;

    /// <summary>
    /// §2.28 r4: por qué el play no envía cuando el lote espera envío: sin correo activo manda la leyenda
    /// literal; con correo activo pero sin destinatarios enviables, la leyenda de que no hay nada que enviar.
    /// </summary>
    private string AwaitingSendLegend => CanSendEmails
        ? OffersRetryFailed
            ? ExecutionNotices.RetryFailedActionLegend
            : ExecutionNotices.SendEmailsActionLegend
        : !HasActiveEmailConfigured
            ? MissingEmailLegendText
            : EmailPhaseNotices.NoSendableRecipientsLegend;

    /// <summary>Nombre accesible del botón: es sólo un ícono, así que el lector de pantalla lee esto.</summary>
    public string PrimaryActionAutomationName => ActionState == PrimaryActionState.Running
        ? "Pedir que el proceso se detenga"
        : IsAwaitingSend
            ? OffersRetryFailed
                ? ExecutionNotices.RetryFailedActionLegend
                : ExecutionNotices.SendEmailsActionLegend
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

        if (_emailSender is not null)
        {
            _emailSender.RecipientStatusChanged += OnEmailRecipientStatusChanged;
        }
    }

    /// <summary>Se llama al cerrar la pantalla: suelta los dos avisos para no tocar una pantalla que ya no está.</summary>
    private void DisposeEmailScreen()
    {
        if (_outlookSession is not null)
        {
            _outlookSession.StatusChanged -= OnOutlookStatusChanged;
        }

        if (_emailSender is not null)
        {
            _emailSender.RecipientStatusChanged -= OnEmailRecipientStatusChanged;
        }
    }

    /// <summary>Deja la pantalla del envío como al abrir la sección: sin lote, sin filas y sin contadores.</summary>
    private void ResetEmailSendScreen()
    {
        _emailRosterBatchId = null;
        _snapshotPhase3Completed = false;
        _phaseThreeCompleted = false;
        _hasSendableRecipients = false;
        _batchCompleted = false;
        ClearEmailRoster();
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
        int? batchId = _batch?.BatchId;

        if (batchId is not int id)
        {
            _phaseThreeCompleted = false;
            _hasSendableRecipients = false;
            ClearEmailRoster();
            HasActiveEmailConfigured = await ReadHasActiveEmailAsync().ConfigureAwait(true);
            NotifySendEmailsChanged();

            return;
        }

        _emailRosterBatchId = id;
        _phaseThreeCompleted = await IsPhaseThreeCompletedAsync(id).ConfigureAwait(true);
        await ReloadEmailRosterAsync(id).ConfigureAwait(true);
        HasActiveEmailConfigured = await ReadHasActiveEmailAsync().ConfigureAwait(true);
        NotifySendEmailsChanged();
    }

    /// <summary>Vuelve a leer los destinatarios del lote desde la base y actualiza lista y contador juntos.</summary>
    private async Task ReloadEmailRosterAsync(int batchId)
    {
        IReadOnlyList<BatchRecipient>? recipients = await ReadRecipientsAsync(batchId).ConfigureAwait(true);

        if (recipients is null)
        {
            ClearEmailRoster();
            _hasSendableRecipients = false;
            NotifySendEmailsChanged();

            return;
        }

        ApplyEmailRoster(recipients);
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

    /// <summary>Vuelca la lista y el contador desde los destinatarios persistidos: una sola fuente para los dos.</summary>
    private void ApplyEmailRoster(IReadOnlyList<BatchRecipient> recipients)
    {
        EmailProgressRows.Clear();

        foreach (BatchRecipient recipient in recipients)
        {
            EmailProgressRows.Add(EmailProgressRow.From(recipient));
        }

        int available = recipients.Count(IsSendable);
        int sent = recipients.Count(recipient => IsSendable(recipient) && recipient.SendStatus == SendStatus.ENVIADO);
        int pending = available - sent;

        EmailSentCount = sent;
        EmailPendingCount = pending;
        EmailCounterText = EmailPhaseNotices.Counter(sent, pending);
        HasEmailRoster = recipients.Count > 0;
        _hasSendableRecipients = available > 0;
        _hasRetryableFailed = recipients.Any(recipient =>
            IsSendable(recipient) && recipient.SendStatus == SendStatus.FALLIDO);
        _hasPendingSendable = recipients.Any(recipient =>
            IsSendable(recipient) && recipient.SendStatus == SendStatus.PENDIENTE);
        NotifySendEmailsChanged();
    }

    /// <summary>Un destinatario es enviable con PDF GENERADO y correo registrado (§3 Fase 4).</summary>
    private static bool IsSendable(BatchRecipient recipient) =>
        recipient.PdfStatus == PdfStatus.GENERADO && !string.IsNullOrWhiteSpace(recipient.Email);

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

    private void ClearEmailRoster()
    {
        EmailProgressRows.Clear();
        EmailSentCount = 0;
        EmailPendingCount = 0;
        EmailCounterText = string.Empty;
        HasEmailRoster = false;
        _hasRetryableFailed = false;
        _hasPendingSendable = false;
    }

    /// <summary>
    /// S98: al confirmar «Cancelar y deshacer» o «Detener aquí» se vacía el listado de correos y sus contadores y el
    /// lote se suelta de la lista, para que ningún aviso posterior lo vuelva a llenar. La base y el Historial
    /// conservan los estados reales del lote y de cada correo.
    /// </summary>
    private void ClearEmailRosterOnStop()
    {
        _emailRosterBatchId = null;
        _hasSendableRecipients = false;
        ClearEmailRoster();
        NotifySendEmailsChanged();
    }

    /// <summary>
    /// §2.30 r10: el servicio avisa del estado que ya quedó en la base; la pantalla relee la lista del mismo dato.
    /// En la aplicación el aviso cambia al hilo de la interfaz; sin aplicación WPF (pruebas) se aplica en el acto.
    /// </summary>
    private void OnEmailRecipientStatusChanged(object? sender, EmailRecipientStatusChange change)
    {
        if (_disposed || _emailRosterBatchId != change.BatchId || _recipients is null)
        {
            return;
        }

        try
        {
            System.Windows.Threading.Dispatcher? dispatcher = System.Windows.Application.Current?.Dispatcher;

            if (dispatcher is not null)
            {
                if (dispatcher.CheckAccess())
                {
                    _ = ReloadEmailRosterAsync(change.BatchId);
                }
                else
                {
                    dispatcher.BeginInvoke(new Action(() => _ = ReloadEmailRosterAsync(change.BatchId)));
                }

                return;
            }

            IReadOnlyList<BatchRecipient>? recipients = ReadRecipientsAsync(change.BatchId)
                .ConfigureAwait(false)
                .GetAwaiter()
                .GetResult();

            if (recipients is not null)
            {
                ApplyEmailRoster(recipients);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // B2 y B3: nunca se registra el objeto excepción crudo; su mensaje podría traer contenido del correo.
            Log.Warning(
                "No se pudo actualizar la lista de progreso del envío ({Tipo})",
                exception.GetType().Name);
        }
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
        NotifyStopActionsChanged();
        NotifyPrimaryActionChanged();
    }

    partial void OnHasActiveEmailConfiguredChanged(bool value) => NotifySendEmailsChanged();
}
