using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// §2.30 r7-r12 (spec 0.31, S67): el envío de un correo individual por Outlook web. Vive aparte de
/// <c>PlaywrightOutlookBrowser.cs</c> para respetar el límite de líneas de S2.
/// </summary>
/// <remarks>
/// <para>
/// <b>Los selectores de este archivo son los candidatos tolerantes a español e inglés de Outlook web</b>:
/// Outlook cambia sus atributos con el idioma y con el flujo de Microsoft, así que cada paso prueba varios
/// candidatos en orden y el primero visible es el que usa.
/// </para>
/// <para>
/// El correo se arma con el destinatario, el asunto, el cuerpo y el PDF adjunto
/// (<see cref="OutlookEmailMessage.AttachmentPath"/>, que sale de <c>BatchRecipient.PdfPath</c>). Desde S95/T43
/// cada campo se verifica de vuelta, el adjunto debe estar visible y cargado, y antes de pulsar «Enviar» se
/// comprueba otra vez todo; si el compositor no se cierra tras Enviar se devuelve el fallo con diagnóstico y
/// se recupera la bandeja en el host actual, sin descartar.
/// </para>
/// </remarks>
public sealed partial class PlaywrightOutlookBrowser
{
    private readonly TimeSpan _sendStepTimeout = StepTimeout;
    private readonly TimeSpan _sendPollInterval = PollInterval;

    // Pantalla de ingreso: la misma que usa el motor de sesión (T12), incluida la «Selección de la cuenta»
    // de Microsoft, que también significa que no hay sesión (T21, §2.30 r16).
    private static readonly string[] LoginMarkers =
    [
        .. AccountFields,
        .. PasswordFields,
        .. OutlookAccountChooser.PageSelectors,
    ];

    /// <inheritdoc />
    public async Task<OutlookSendResult> SendEmailAsync(
        OutlookEmailMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        if (!File.Exists(message.AttachmentPath))
        {
            return OutlookSendResult.Failed("El PDF adjunto del jubilado no está en su ruta.");
        }

        bool composerOpened = false;
        // S127/T72: el diagnóstico del adjunto es de este destinatario; nunca arrastra el del anterior.
        _attachmentDiagnostic = AttachmentDiagnosticNotTried;

        try
        {
            if (await AnyVisibleAsync(LoginMarkers).ConfigureAwait(false))
            {
                return OutlookSendResult.SessionExpired();
            }

            // S110/T58: se cierra cualquier diálogo modal del compositor antes de abrir uno nuevo.
            await CloseComposerDialogsAsync(cancellationToken).ConfigureAwait(false);

            // S95/T43: si quedó un compositor abierto de un intento anterior, se cierra/recupera la bandeja
            // antes de buscar «Nuevo mensaje», para no encadenar «No se encontró el botón».
            if (!await TryOpenComposerAsync(cancellationToken).ConfigureAwait(false))
            {
                return await FailSendAsync(
                        message,
                        "No se encontró el botón «Nuevo mensaje» en Outlook web.",
                        composerOpened: false,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            composerOpened = true;

            if (!await WaitVisibleAsync(OutlookComposerSelectors.SubjectFields, cancellationToken).ConfigureAwait(false))
            {
                return await FailSendAsync(
                        message,
                        "Outlook no abrió el compositor del correo.",
                        composerOpened,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            // S94/T42: se escribe con teclado real sobre el campo Para/To y se confirma con Enter.
            if (!await TypeRecipientAsync(message.To, OutlookComposerSelectors.ToFields).ConfigureAwait(false))
            {
                return await FailSendAsync(
                        message,
                        "No se encontró el campo «Para» del correo.",
                        composerOpened,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            // S93/T41: se confirma el destinatario antes de seguir; si no queda como chip o campo vacío, falla.
            if (!await ConfirmRecipientAsync(message.To, OutlookComposerSelectors.ToFields, cancellationToken).ConfigureAwait(false))
            {
                return await FailSendAsync(
                        message,
                        EmailSendText.RecipientFailureReason,
                        composerOpened,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            // §2.30 r17: con copia configurada se abre y se llena el campo Cc; sin copia no se toca.
            if (message.Cc.Count > 0 && !await AddCcAsync(message, cancellationToken).ConfigureAwait(false))
            {
                return await FailSendAsync(message, EmailSendText.CcFailureReason, composerOpened, cancellationToken)
                    .ConfigureAwait(false);
            }

            // S95/T43: se espera a que el compositor se estabilice tras confirmar el chip antes de llenar.
            if (!await WaitComposerStableAsync(cancellationToken).ConfigureAwait(false))
            {
                return await FailSendAsync(
                        message,
                        "Outlook no abrió el compositor del correo.",
                        composerOpened,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            string[] paragraphs = OutlookEmailBody.SplitParagraphs(message.Body);

            if (paragraphs.Length == 0)
            {
                paragraphs = [message.Body ?? string.Empty];
            }

            // S95/T43: Asunto y cuerpo con lectura de vuelta y reintento hasta el plazo.
            ComposerReadyOutcome fill = await FillComposerContentAsync(message.Subject, paragraphs, cancellationToken)
                .ConfigureAwait(false);

            if (fill != ComposerReadyOutcome.Ready)
            {
                return await FailSendAsync(message, ReasonFor(fill), composerOpened, cancellationToken)
                    .ConfigureAwait(false);
            }

            // S93/T41 y S95/T43: el PDF se adjunta y debe quedar visible y cargado antes de seguir.
            if (!await AttachPdfAsync(message.AttachmentPath, cancellationToken).ConfigureAwait(false))
            {
                return await FailSendAsync(
                        message,
                        EmailSendText.AttachmentFailureReason,
                        composerOpened,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            // §2.30 r28 (S150): con el mensaje ya compuesto y antes de pulsar «Enviar», se comprueba el «De».
            if (!await FromMatchesExpectedAsync(message, cancellationToken).ConfigureAwait(false))
            {
                return await FailSendAsync(message, EmailSendText.FromMismatchReason, composerOpened, cancellationToken)
                    .ConfigureAwait(false);
            }

            return await SendAndConfirmAsync(
                    message,
                    paragraphs,
                    Path.GetFileName(message.AttachmentPath),
                    composerOpened,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (PlaywrightException)
        {
            // B3: el motivo que sale de aquí va a la pantalla, a la base y a la bitácora de errores, así que nunca
            // arrastra el texto de la excepción de Playwright ni lo tecleado en el compositor (§2.29 r3).
            return await FailSendAsync(message, EmailSendText.SendFailureReason, composerOpened, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// S95/T43: antes de buscar «Nuevo mensaje», cierra o recupera el compositor que haya quedado abierto de un
    /// intento anterior y reintenta la búsqueda una vez.
    /// </summary>
    private async Task<bool> TryOpenComposerAsync(CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // S110/T58: los diálogos modales del compositor se cierran antes y después de descartarlo.
            await CloseComposerDialogsAsync(cancellationToken).ConfigureAwait(false);

            if (await IsComposerOpenAsync().ConfigureAwait(false))
            {
                await DiscardComposerAsync().ConfigureAwait(false);
                await CloseComposerDialogsAsync(cancellationToken).ConfigureAwait(false);
            }

            if (await WaitVisibleAsync(OutlookComposerSelectors.NewMessageButtons, cancellationToken).ConfigureAwait(false)
                && await ClickFirstVisibleAsync(OutlookComposerSelectors.NewMessageButtons).ConfigureAwait(false))
            {
                return true;
            }

            if (!await IsComposerOpenAsync().ConfigureAwait(false))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// S95/T43: espera el adjunto cargado y Send habilitado en dos sondeos seguidos, verifica otra vez Asunto,
    /// cuerpo y adjunto, pulsa Enviar y, si aparece el modal «Please wait to send», lo cierra y reintenta.
    /// </summary>
    private async Task<OutlookSendResult> SendAndConfirmAsync(
        OutlookEmailMessage message,
        string[] paragraphs,
        string attachmentName,
        bool composerOpened,
        CancellationToken cancellationToken)
    {
        bool clickedSend = false;
        DateTime sendRetryDeadline = DateTime.MaxValue;
        int sendAttempts = 0;
        const int MaxSendAttempts = 3;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // R4-001: el reintento tras cerrar «Please wait to send» es acotado: como mucho tres clics de
            // Enviar y un plazo desde el primero; si el modal se repite, el destinatario falla y la tanda sigue.
            if (clickedSend && (sendAttempts >= MaxSendAttempts || DateTime.UtcNow >= sendRetryDeadline))
            {
                return await FailSendAfterSendAsync(message, EmailSendText.SendRetryLimitReason, cancellationToken)
                    .ConfigureAwait(false);
            }

            ComposerReadyOutcome ready = await WaitReadyToSendAsync(
                    message.Subject,
                    paragraphs,
                    attachmentName,
                    cancellationToken)
                .ConfigureAwait(false);

            if (ready != ComposerReadyOutcome.Ready)
            {
                string reason = ReasonFor(ready);

                return clickedSend
                    ? await FailSendAfterSendAsync(message, reason, cancellationToken).ConfigureAwait(false)
                    : await FailSendAsync(message, reason, composerOpened, cancellationToken).ConfigureAwait(false);
            }

            string? verification = await VerifyBeforeSendAsync(message.Subject, paragraphs, attachmentName)
                .ConfigureAwait(false);

            if (verification is not null)
            {
                return clickedSend
                    ? await FailSendAfterSendAsync(message, verification, cancellationToken).ConfigureAwait(false)
                    : await FailSendAsync(message, verification, composerOpened, cancellationToken).ConfigureAwait(false);
            }

            await CloseWaitToSendDialogAsync().ConfigureAwait(false);
            await CloseComposerDialogsAsync(cancellationToken).ConfigureAwait(false);
            SendButtonClickResult click = await ClickSendButtonAsync(cancellationToken).ConfigureAwait(false);

            if (click == SendButtonClickResult.Disabled)
            {
                return clickedSend
                    ? await FailSendAfterSendAsync(message, EmailSendText.SendDisabledReason, cancellationToken).ConfigureAwait(false)
                    : await FailSendAsync(message, EmailSendText.SendDisabledReason, composerOpened, cancellationToken).ConfigureAwait(false);
            }

            if (click == SendButtonClickResult.ClickFailed)
            {
                // S109/T57: había un Enviar visible y habilitado, pero el clic no se pudo completar: no es
                // «no encontrado» y no se marca como enviado si todavía no se había pulsado antes.
                return clickedSend
                    ? await FailSendAfterSendAsync(message, OutlookSendReasons.SendClickFailureReason, cancellationToken).ConfigureAwait(false)
                    : await FailSendAsync(message, OutlookSendReasons.SendClickFailureReason, composerOpened, cancellationToken).ConfigureAwait(false);
            }

            if (click == SendButtonClickResult.NotFound)
            {
                const string reason = "No se encontró el botón «Enviar» de Outlook.";

                return clickedSend
                    ? await FailSendAfterSendAsync(message, reason, cancellationToken).ConfigureAwait(false)
                    : await FailSendAsync(message, reason, composerOpened, cancellationToken).ConfigureAwait(false);
            }

            clickedSend = true;
            sendAttempts++;

            if (sendAttempts == 1)
            {
                sendRetryDeadline = DateTime.UtcNow.Add(_sendStepTimeout);
            }

            SendAttemptOutcome outcome = await WaitAfterSendAsync(cancellationToken).ConfigureAwait(false);

            if (outcome == SendAttemptOutcome.Retry)
            {
                continue;
            }

            if (outcome == SendAttemptOutcome.SessionExpired)
            {
                return OutlookSendResult.SessionExpired();
            }

            if (outcome == SendAttemptOutcome.Sent)
            {
                return OutlookSendResult.Sent;
            }

            return await FailSendAfterSendAsync(
                    message,
                    "Outlook no cerró el compositor: no se pudo confirmar el envío.",
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static string ReasonFor(ComposerReadyOutcome outcome) => outcome switch
    {
        ComposerReadyOutcome.SubjectMissing => EmailSendText.SubjectFailureReason,
        ComposerReadyOutcome.BodyMissing => EmailSendText.BodyFailureReason,
        ComposerReadyOutcome.AttachmentMissing => EmailSendText.AttachmentFailureReason,
        _ => EmailSendText.SendDisabledReason,
    };

    /// <summary>
    /// §2.30 r8, r11, r17 y S90: si el fallo no es de sesión, deja el diagnóstico en errores.log y descarta el
    /// compositor abierto antes de devolver el motivo original.
    /// </summary>
    private async Task<OutlookSendResult> FailSendAsync(
        OutlookEmailMessage message,
        string reason,
        bool composerOpened,
        CancellationToken cancellationToken)
    {
        if (await AnyVisibleAsync(LoginMarkers).ConfigureAwait(false))
        {
            return OutlookSendResult.SessionExpired();
        }

        await LogSendDiagnosticAsync(reason, message).ConfigureAwait(false);

        if (composerOpened)
        {
            await DiscardComposerAsync().ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();

        return OutlookSendResult.Failed(reason);
    }

    /// <summary>Espera a que uno de los selectores esté visible, o a que venza el plazo del paso.</summary>
    private async Task<bool> WaitVisibleAsync(string[] selectors, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await AnyVisibleAsync(selectors).ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }
}
