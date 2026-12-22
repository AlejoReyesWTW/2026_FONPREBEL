using System.Globalization;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Application.Services;

/// <summary>
/// §2.30 r7-r13 (spec 0.31, S67): envío de la fase 4 por Outlook web. El navegador y la sesión quedan detrás de
/// sus interfaces, así que la tanda se prueba sin abrir Edge.
/// </summary>
/// <remarks>
/// <para>
/// El orden de las reglas es el de la spec: sin correo activo no arranca (§2.30 r13), sin sesión activa no envía
/// nada, y cada destinatario queda en la base en el momento —<see cref="SendStatus.ENVIANDO"/> antes de enviar,
/// <see cref="SendStatus.ENVIADO"/> con su confirmación o <see cref="SendStatus.FALLIDO"/> con su motivo—.
/// </para>
/// <para>
/// Un fallo no frena la tanda (§2.30 r8). Lo que quedó <see cref="SendStatus.ENVIANDO"/> o
/// <see cref="SendStatus.INCIERTO"/> de una corrida anterior pasa a <see cref="SendStatus.INCIERTO"/> con su
/// motivo y no se reenvía solo. Una sesión vencida se reintenta una vez y, si no vuelve, la tanda se detiene con
/// lo enviado confirmado y el resto pendiente (§2.30 r11). El punto de control de cancelación corre entre
/// correo y correo, nunca a mitad de un envío (§2.30 r12).
/// </para>
/// <para>
/// Nunca se registra la contraseña ni el contenido del correo (§2.29 r3). Las excepciones de envío van a la
/// bitácora de errores con su tipo y su mensaje.
/// </para>
/// </remarks>
public sealed partial class EmailSendingService : IEmailSendingService
{
    private readonly IEmailSettingsStore _emailSettings;
    private readonly IOutlookSessionService _session;
    private readonly IOutlookBrowserFactory _browsers;
    private readonly IBatchRecipientService _recipients;
    private readonly IOutlookProfileLock _profileLock;
    private readonly ILogger<EmailSendingService> _logger;

    /// <inheritdoc />
    public event EventHandler<EmailRecipientStatusChange>? RecipientStatusChanged;

    /// <summary>
    /// Recorre la tanda que ya viene de <c>SendBatchAsync</c>, que es quien toma el perfil de Edge de Outlook
    /// mientras dura el navegador abierto.
    /// </summary>
    private async Task<EmailSendRunResult> SendBatchCoreAsync(
        EmailSendRequest request,
        EmailBatchCheckpoint? checkpoint = null,
        CancellationToken cancellationToken = default)
    {
        string batch = BatchLabel(request);

        // §2.30 r13: sin correo activo la fase no arranca; no se abre Edge ni se toca ningún destinatario.
        ConfigurationReadResult<EmailSettings> settings = await _emailSettings
            .ReadAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!settings.Succeeded
            || settings.Value is null
            || string.IsNullOrWhiteSpace(settings.Value.Account))
        {
            _logger.LogWarning(
                "Fase 4: no se envió ningún correo — {Motivo:l}.", EmailSendText.NotConfiguredLegend);

            return new EmailSendRunResult(EmailSendRunOutcome.NotConfigured, EmailSendText.NotConfiguredLegend);
        }

        // §2.30 r17: la copia configurada se lee y se parte una sola vez para toda la tanda.
        IReadOnlyList<string> cc = EmailSettingsValidation.SplitCcAddresses(settings.Value.Cc);

        // Antes de empezar: la sesión de Outlook tiene que quedar activa; si no, no se envía nada. S102: modo
        // envío (headless; visible sólo si el ingreso o el 2FA necesitan al analista).
        OutlookSessionResult session = await _session
            .EnsureSessionAsync(cancellationToken, OutlookSessionMode.Send)
            .ConfigureAwait(false);

        if (!session.SessionActive)
        {
            string message = string.IsNullOrWhiteSpace(session.Message)
                ? "No hay una sesión activa de Outlook."
                : session.Message;

            EmailSendRunOutcome outcome = session.Outcome == OutlookSessionOutcome.NotConfigured
                ? EmailSendRunOutcome.NotConfigured
                : EmailSendRunOutcome.SessionNotActive;

            _logger.LogWarning(
                "Fase 4: no se envió ningún correo — lote {Lote:l}: {Motivo:l}", batch, message);

            return new EmailSendRunResult(outcome, message);
        }

        BatchOperationResult<IReadOnlyList<BatchRecipient>> listed = await _recipients
            .ListAsync(request.BatchId, cancellationToken)
            .ConfigureAwait(false);

        if (!listed.Succeeded)
        {
            string detail = listed.Detail ?? "no se pudo leer la lista de destinatarios del lote";

            _logger.LogWarning(
                "Fase 4: no se pudo preparar la lista de correos — lote {Lote:l}: {Motivo:l}",
                batch,
                detail);

            return new EmailSendRunResult(EmailSendRunOutcome.Failed, detail);
        }

        List<BatchRecipient> recipients = [.. listed.Value!];

        if (!request.RetryFailed)
        {
            await MarkHalfwayAsUncertainAsync(request, batch, recipients, cancellationToken).ConfigureAwait(false);
        }

        (List<BatchRecipient> pending, int available, int skipped) =
            PrepareMailingList(batch, recipients, request.RetryFailed);
        int initialPending = pending.Count;

        if (initialPending == 0)
        {
            _logger.LogInformation(
                "Fase 4: lote {Lote:l} sin correos pendientes por enviar; disponibles: {Disponibles}.",
                batch,
                available);

            return new EmailSendRunResult(
                EmailSendRunOutcome.Completed,
                "No hay correos pendientes por enviar.",
                Skipped: skipped,
                Available: available);
        }

        return await SendPendingAsync(
                request,
                batch,
                pending,
                initialPending,
                available,
                skipped,
                cc,
                settings.Value.Account.Trim(),
                request.RetryFailed,
                checkpoint,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Abre el navegador y recorre los pendientes uno por uno, con la recuperación de sesión y la cancelación.</summary>
    private async Task<EmailSendRunResult> SendPendingAsync(
        EmailSendRequest request,
        string batch,
        List<BatchRecipient> pending,
        int initialPending,
        int available,
        int skipped,
        IReadOnlyList<string> cc,
        string fromAccount,
        bool retryFailed,
        EmailBatchCheckpoint? checkpoint,
        CancellationToken cancellationToken)
    {
        IOutlookBrowser? browser = null;
        int sent = 0;
        int failed = 0;
        int processed = 0;
        int index = 0;
        HashSet<string> attempted = [];

        try
        {
            browser = _browsers.Create();
            await browser.OpenAsync(cancellationToken, headless: true).ConfigureAwait(false);

            while (true)
            {
                while (index < pending.Count && !IsPendingForStatus(pending[index].SendStatus, retryFailed))
                {
                    index++;
                }

                if (index >= pending.Count)
                {
                    break;
                }

                BatchRecipient current = pending[index];

                if (string.IsNullOrWhiteSpace(current.PdfPath))
                {
                    await MarkFailedAsync(
                            request,
                            batch,
                            current,
                            "SIN_PDF",
                            "El jubilado no tiene la ruta del PDF adjunto.",
                            CancellationToken.None)
                        .ConfigureAwait(false);
                    failed++;
                    processed++;
                    attempted.Add(current.Cedula);

                    if (await CheckpointAsync(checkpoint, processed, available).ConfigureAwait(false))
                    {
                        return Cancelled(batch, sent, failed, skipped, available, initialPending - processed);
                    }

                    index++;
                    continue;
                }

                SendStatus previousStatus = current.SendStatus;
                current.SendStatus = SendStatus.ENVIANDO;
                BatchOperationResult started = await _recipients
                    .UpdateSendStatusAsync(
                        new RecipientSendUpdate(request.BatchId, current.Cedula, SendStatus.ENVIANDO),
                        CancellationToken.None)
                    .ConfigureAwait(false);

                if (!started.Succeeded)
                {
                    _logger.LogWarning(
                        "Lote {Lote:l}: no se pudo marcar ENVIANDO el correo a {Cedula:l} — {Motivo:l}",
                        batch,
                        current.Cedula,
                        started.Detail);
                }
                else
                {
                    NotifyRecipientChanged(request.BatchId, current.Cedula, SendStatus.ENVIANDO);
                }

                // B5 (§2.30 r12): el token de la parada cancela la espera de sesión, nunca un envío a medias; el
                // punto de control entre correo y correo es el que atiende la parada pedida.
                string email = current.Email!.Trim();
                OutlookSendResult outcome = await SendOneAsync(
                        browser,
                        batch,
                        current,
                        email,
                        cc,
                        fromAccount,
                        EmailSendText.PeriodFromSheet(request.PlanillaSheet, DateTime.Now),
                        CancellationToken.None)
                    .ConfigureAwait(false);

                if (outcome.Outcome == OutlookSendOutcome.SessionExpired)
                {
                    await RevertToPendingAsync(request, current, retryFailed, previousStatus, CancellationToken.None)
                        .ConfigureAwait(false);

                    // B6: el navegador que tiene abierto el perfil de Edge se cierra antes de pedir la sesión de
                    // nuevo; si no, el motor de sesión abriría un segundo contexto sobre la misma carpeta.
                    await browser.DisposeAsync().ConfigureAwait(false);
                    browser = null;

                    OutlookSessionResult renewed = await _session
                        .EnsureSessionAsync(cancellationToken, OutlookSessionMode.Send)
                        .ConfigureAwait(false);

                    if (!renewed.SessionActive)
                    {
                        int remaining = initialPending - processed;
                        string reason = string.IsNullOrWhiteSpace(renewed.Message)
                            ? "La sesión de Outlook no quedó activa."
                            : renewed.Message;

                        _logger.LogWarning(
                            "Lote {Lote:l}: envío de correos detenido — la sesión de Outlook no se recuperó tras dos " +
                            "intentos ({Motivo:l}). Enviados: {Enviados}; pendientes: {Pendientes}.",
                            batch,
                            reason,
                            sent,
                            remaining);

                        return new EmailSendRunResult(
                            EmailSendRunOutcome.StoppedBySession,
                            reason,
                            sent,
                            failed,
                            skipped,
                            available,
                            remaining);
                    }

                    _logger.LogInformation(
                        "Lote {Lote:l}: sesión de Outlook recuperada; la tanda sigue desde el primer pendiente.",
                        batch);

                    browser = _browsers.Create();
                    await browser.OpenAsync(cancellationToken, headless: true).ConfigureAwait(false);

                    pending = await ReloadPendingAsync(request, batch, retryFailed, attempted, CancellationToken.None)
                        .ConfigureAwait(false);
                    index = 0;
                    continue;
                }

                if (outcome.Outcome == OutlookSendOutcome.Sent)
                {
                    BatchOperationResult stored = await _recipients
                        .UpdateSendStatusAsync(
                            new RecipientSendUpdate(
                                request.BatchId,
                                current.Cedula,
                                SendStatus.ENVIADO,
                                DateTime.UtcNow),
                            CancellationToken.None)
                        .ConfigureAwait(false);

                    if (!stored.Succeeded)
                    {
                        // S145: la bitácora nombra al destinatario por su cédula, nunca por su dirección de correo.
                        _logger.LogWarning(
                            "Lote {Lote:l}: Outlook confirmó el envío a {Cedula:l} pero no se pudo guardar ENVIADO — {Motivo:l}",
                            batch,
                            current.Cedula,
                            stored.Detail);
                    }
                    else
                    {
                        NotifyRecipientChanged(request.BatchId, current.Cedula, SendStatus.ENVIADO);
                    }

                    current.SendStatus = SendStatus.ENVIADO;
                    sent++;
                    processed++;
                    _logger.LogInformation("Lote {Lote:l}: Correo a {Cedula:l}: enviado.", batch, current.Cedula);
                }
                else
                {
                    string reason = string.IsNullOrWhiteSpace(outcome.FailureReason)
                        ? "Outlook no pudo enviar el correo."
                        : outcome.FailureReason!;

                    await MarkFailedAsync(request, batch, current, "ENVIO_FALLIDO", reason, CancellationToken.None)
                        .ConfigureAwait(false);
                    failed++;
                    processed++;
                }

                attempted.Add(current.Cedula);

                if (await CheckpointAsync(checkpoint, processed, available).ConfigureAwait(false))
                {
                    return Cancelled(batch, sent, failed, skipped, available, initialPending - processed);
                }

                index++;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // B3: la falla se registra con su tipo y un motivo seguro y estable; el texto de la excepción no va
            // a la bitácora ni a la pantalla (§2.29 r3).
            _logger.LogError(
                "Lote {Lote:l}: la tanda de correos se detuvo por una falla ({Tipo:l}) — {Motivo:l}",
                batch,
                exception.GetType().Name,
                EmailSendText.UnexpectedFailureReason);

            return new EmailSendRunResult(
                EmailSendRunOutcome.Failed,
                EmailSendText.UnexpectedFailureReason,
                sent,
                failed,
                skipped,
                available,
                initialPending - processed);
        }
        finally
        {
            if (browser is not null)
            {
                await browser.DisposeAsync().ConfigureAwait(false);
            }
        }

        int pendingLeft = initialPending - processed;

        return new EmailSendRunResult(
            EmailSendRunOutcome.Completed,
            $"Correos enviados: {sent}; fallidos: {failed}.",
            sent,
            failed,
            skipped,
            available,
            pendingLeft);
    }

}
