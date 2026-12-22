using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Application.Services;

/// <summary>
/// §2.30 r8-r15: las piezas del recorrido de envío que viven aparte de <c>EmailSendingService.cs</c> para
/// respetar el límite de líneas de S2: armar el correo, la lista de pendientes y el estado de cada destinatario.
/// </summary>
public sealed partial class EmailSendingService
{
    public EmailSendingService(
        IEmailSettingsStore emailSettings,
        IOutlookSessionService session,
        IOutlookBrowserFactory browsers,
        IBatchRecipientService recipients,
        IOutlookProfileLock profileLock,
        ILogger<EmailSendingService> logger)
    {
        ArgumentNullException.ThrowIfNull(emailSettings);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(browsers);
        ArgumentNullException.ThrowIfNull(recipients);
        ArgumentNullException.ThrowIfNull(profileLock);
        ArgumentNullException.ThrowIfNull(logger);

        _emailSettings = emailSettings;
        _session = session;
        _browsers = browsers;
        _recipients = recipients;
        _profileLock = profileLock;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<EmailSendRunResult> SendBatchAsync(
        EmailSendRequest request,
        EmailBatchCheckpoint? checkpoint = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // La tanda toma el perfil de Edge de Outlook mientras dura entera: la comprobación de conexión no abre
        // un segundo navegador sobre la misma carpeta y lee el estado que la base ya guarda (S69).
        using IDisposable profile = await _profileLock.EnterAsync(cancellationToken).ConfigureAwait(false);

        return await SendBatchCoreAsync(request, checkpoint, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Envía un correo de un destinatario; una excepción del navegador se vuelve un fallo con su motivo.</summary>
    private async Task<OutlookSendResult> SendOneAsync(
        IOutlookBrowser browser,
        string batch,
        BatchRecipient recipient,
        string email,
        IReadOnlyList<string> cc,
        string fromAccount,
        EmailSendPeriod period,
        CancellationToken cancellationToken)
    {
        // S79/T27: asunto con mes, año y nombre del jubilado; cuerpo con el texto del analista y el mes y año
        // de la pestaña de la PLANILLA que se procesó. §2.30 r17: la copia visible de la tanda va en Cc.
        // §2.30 r28 (S150): el remitente esperado es la cuenta configurada; el navegador comprueba el «De» real.
        OutlookEmailMessage message = new(
            email,
            EmailSendText.Subject(period, recipient.FullName),
            EmailSendText.Body(period),
            recipient.PdfPath!)
        {
            Cc = cc,
            ExpectedFrom = fromAccount,
        };

        try
        {
            return await browser.SendEmailAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // B3: ni el texto de la excepción ni el contenido del correo van a la bitácora ni a la base. Queda el
            // tipo de la excepción y un motivo seguro y estable (§2.29 r3).
            // S145: la dirección de correo no se escribe en la bitácora; el destinatario se nombra por su cédula.
            _logger.LogError(
                "Lote {Lote:l}: Correo a {Cedula:l}: falló con una excepción del navegador ({Tipo:l}) — {Motivo:l}",
                batch,
                recipient.Cedula,
                exception.GetType().Name,
                EmailSendText.SendFailureReason);

            return OutlookSendResult.Failed(EmailSendText.SendFailureReason);
        }
    }

    /// <summary>
    /// §2.30 r9 y §2.30 r15: lo que quedó a medias de una corrida anterior pasa a INCIERTO con su motivo y no se
    /// reenvía solo; un FALLIDO tampoco se reintenta solo. El reintento explícito del play (S114) toma ambos.
    /// </summary>
    private async Task MarkHalfwayAsUncertainAsync(
        EmailSendRequest request,
        string batch,
        List<BatchRecipient> recipients,
        CancellationToken cancellationToken)
    {
        foreach (BatchRecipient recipient in recipients)
        {
            if (recipient.SendStatus is not (SendStatus.ENVIANDO or SendStatus.INCIERTO))
            {
                continue;
            }

            BatchOperationResult stored = await _recipients
                .UpdateSendStatusAsync(
                    new RecipientSendUpdate(
                        request.BatchId,
                        recipient.Cedula,
                        SendStatus.INCIERTO,
                        ErrorCode: EmailSendText.HalfwayErrorCode,
                        ErrorMessage: EmailSendText.HalfwayReason),
                    cancellationToken)
                .ConfigureAwait(false);

            if (!stored.Succeeded)
            {
                _logger.LogWarning(
                    "Lote {Lote:l}: no se pudo marcar INCIERTO el correo a {Cedula:l} — {Motivo:l}",
                    batch,
                    recipient.Cedula,
                    stored.Detail);
                continue;
            }

            recipient.SendStatus = SendStatus.INCIERTO;
            recipient.LastErrorCode = EmailSendText.HalfwayErrorCode;
            recipient.LastErrorMessage = EmailSendText.HalfwayReason;
            NotifyRecipientChanged(request.BatchId, recipient.Cedula, SendStatus.INCIERTO, EmailSendText.HalfwayReason);
            _logger.LogWarning(
                "Lote {Lote:l}: Correo a {Cedula:l}: {Motivo:l}; queda INCIERTO y no se reenvía solo.",
                batch,
                recipient.Cedula,
                EmailSendText.HalfwayReason);
        }
    }

    /// <summary>
    /// Arma la lista de disponibles y pendientes; un jubilado sin correo o con correo mal formado queda omitido y
    /// fuera, sin contar como fallo (S115). En la tanda de reintento (S86 y S114) entran los FALLIDO y los
    /// INCIERTO con PDF generado y correo válido: los ENVIADO, los omitidos y los PENDIENTE quedan fuera.
    /// </summary>
    private (List<BatchRecipient> Pending, int Available, int Skipped) PrepareMailingList(
        string batch,
        List<BatchRecipient> recipients,
        bool retryFailed)
    {
        List<BatchRecipient> pending = [];
        int available = 0;
        int skipped = 0;

        foreach (BatchRecipient recipient in recipients)
        {
            if (recipient.PdfStatus != PdfStatus.GENERADO)
            {
                continue;
            }

            if (!RecipientProcessingPolicy.IsDeliverableEmail(recipient.Email))
            {
                if (!retryFailed)
                {
                    skipped++;
                    string reason = string.IsNullOrWhiteSpace(recipient.Email)
                        ? "sin correo registrado"
                        : RecipientProcessingPolicy.InvalidEmailReason;
                    _logger.LogWarning(
                        "Lote {Lote:l}: Correo a {Cedula:l}: {Motivo:l}; no se envía.",
                        batch,
                        recipient.Cedula,
                        reason);
                }

                continue;
            }

            if (retryFailed)
            {
                if (IsPendingForStatus(recipient.SendStatus, retryFailed: true))
                {
                    available++;
                    pending.Add(recipient);
                }

                continue;
            }

            available++;

            if (recipient.SendStatus == SendStatus.PENDIENTE)
            {
                pending.Add(recipient);
            }
        }

        return (pending, available, skipped);
    }

    /// <summary>Estado que entra en la tanda: PENDIENTE en la normal; FALLIDO o INCIERTO en el reintento (S114).</summary>
    private static bool IsPendingForStatus(SendStatus status, bool retryFailed) =>
        retryFailed
            ? status is SendStatus.FALLIDO or SendStatus.INCIERTO
            : status == SendStatus.PENDIENTE;

    private async Task<List<BatchRecipient>> ReloadPendingAsync(
        EmailSendRequest request,
        string batch,
        bool retryFailed,
        IReadOnlySet<string> attempted,
        CancellationToken cancellationToken)
    {
        BatchOperationResult<IReadOnlyList<BatchRecipient>> listed = await _recipients
            .ListAsync(request.BatchId, cancellationToken)
            .ConfigureAwait(false);

        if (!listed.Succeeded)
        {
            _logger.LogWarning(
                "Lote {Lote:l}: no se pudo releer la lista de pendientes — {Motivo:l}",
                batch,
                listed.Detail);

            return [];
        }

        return [.. listed.Value!.Where(recipient =>
            recipient.PdfStatus == PdfStatus.GENERADO
            && RecipientProcessingPolicy.IsDeliverableEmail(recipient.Email)
            && IsPendingForStatus(recipient.SendStatus, retryFailed)
            && !attempted.Contains(recipient.Cedula))];
    }

    /// <summary>
    /// Tras una sesión vencida, devuelve al destinatario al estado que tenía antes del intento: PENDIENTE en la
    /// tanda normal; FALLIDO o INCIERTO —con su motivo— en la tanda de reintento (S86 y S114).
    /// </summary>
    private async Task RevertToPendingAsync(
        EmailSendRequest request,
        BatchRecipient recipient,
        bool retryFailed,
        SendStatus previousStatus,
        CancellationToken cancellationToken)
    {
        SendStatus target = retryFailed
            ? previousStatus is SendStatus.FALLIDO or SendStatus.INCIERTO ? previousStatus : SendStatus.FALLIDO
            : SendStatus.PENDIENTE;
        RecipientSendUpdate update = retryFailed
            ? new RecipientSendUpdate(
                request.BatchId,
                recipient.Cedula,
                target,
                ErrorCode: recipient.LastErrorCode,
                ErrorMessage: recipient.LastErrorMessage)
            : new RecipientSendUpdate(request.BatchId, recipient.Cedula, target);

        BatchOperationResult reverted = await _recipients
            .UpdateSendStatusAsync(update, cancellationToken)
            .ConfigureAwait(false);

        if (!reverted.Succeeded)
        {
            _logger.LogWarning(
                "Lote {BatchId}: no se pudo devolver la cédula {Cedula:l} al estado anterior — {Motivo:l}",
                request.BatchId,
                recipient.Cedula,
                reverted.Detail);
        }

        if (reverted.Succeeded)
        {
            NotifyRecipientChanged(
                request.BatchId,
                recipient.Cedula,
                target,
                retryFailed ? recipient.LastErrorMessage : null);
        }

        recipient.SendStatus = target;

        if (!retryFailed)
        {
            recipient.LastErrorCode = null;
            recipient.LastErrorMessage = null;
        }
    }

    private async Task MarkFailedAsync(
        EmailSendRequest request,
        string batch,
        BatchRecipient recipient,
        string code,
        string reason,
        CancellationToken cancellationToken)
    {
        BatchOperationResult stored = await _recipients
            .UpdateSendStatusAsync(
                new RecipientSendUpdate(
                    request.BatchId,
                    recipient.Cedula,
                    SendStatus.FALLIDO,
                    ErrorCode: code,
                    ErrorMessage: reason),
                cancellationToken)
            .ConfigureAwait(false);

        if (!stored.Succeeded)
        {
            _logger.LogWarning(
                "Lote {Lote:l}: no se pudo guardar FALLIDO para la cédula {Cedula:l} — {Motivo:l}",
                batch,
                recipient.Cedula,
                stored.Detail);
        }

        if (stored.Succeeded)
        {
            NotifyRecipientChanged(request.BatchId, recipient.Cedula, SendStatus.FALLIDO, reason);
        }

        recipient.SendStatus = SendStatus.FALLIDO;
        recipient.LastErrorCode = code;
        recipient.LastErrorMessage = reason;

        // B4 (§3 Fase 4, r10): el destinatario que queda FALLIDO deja su línea de error —nivel Error, sin contenido
        // del correo, sin secretos y sin la dirección— en errores.log, además de la línea de ejecución. S145.
        _logger.LogError(
            "Lote {Lote:l}: Correo a {Cedula:l}: falló: {Motivo:l}.",
            batch,
            recipient.Cedula,
            reason);
    }

    /// <summary>§2.30 r10: avisa del cambio que ya quedó guardado, para que la pantalla relea el mismo dato.</summary>
    private void NotifyRecipientChanged(
        int batchId,
        string cedula,
        SendStatus status,
        string? errorMessage = null) =>
        RecipientStatusChanged?.Invoke(this, new EmailRecipientStatusChange(batchId, cedula, status, errorMessage));

    private static async Task<bool> CheckpointAsync(
        EmailBatchCheckpoint? checkpoint,
        int processed,
        int total) =>
        checkpoint is not null && await checkpoint(processed, total).ConfigureAwait(false);

    private EmailSendRunResult Cancelled(
        string batch,
        int sent,
        int failed,
        int skipped,
        int available,
        int remaining)
    {
        _logger.LogInformation(
            "Lote {Lote:l}: envío de correos cancelado entre un correo y el siguiente. Enviados: {Enviados}; pendientes: {Pendientes}.",
            batch,
            sent,
            remaining);

        return new EmailSendRunResult(
            EmailSendRunOutcome.Cancelled,
            "El analista canceló la corrida entre un correo y el siguiente.",
            sent,
            failed,
            skipped,
            available,
            remaining);
    }

    private static string BatchLabel(EmailSendRequest request) =>
        string.IsNullOrWhiteSpace(request.BatchCode)
            ? request.BatchId.ToString(CultureInfo.InvariantCulture)
            : request.BatchCode!;
}
