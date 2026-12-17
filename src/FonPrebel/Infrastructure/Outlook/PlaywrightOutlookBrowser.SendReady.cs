using FonPrebel.Application.Services;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S95/T43: espera a que el adjunto esté cargado y Send habilitado en dos sondeos seguidos; verifica otra vez
/// Asunto, cuerpo y adjunto antes de Enviar y maneja el modal «Please wait to send» con OK y reintento.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    /// <summary>
    /// S95/T43: espera adjunto visible y cargado y el botón Enviar habilitado en dos sondeos seguidos; si el
    /// re-render borra Asunto o cuerpo, los vuelve a llenar dentro del plazo.
    /// </summary>
    private async Task<ComposerReadyOutcome> WaitReadyToSendAsync(
        string subject,
        string[] paragraphs,
        string attachmentName,
        CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);
        int consecutiveReady = 0;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await CloseWaitToSendDialogAsync().ConfigureAwait(false))
            {
                consecutiveReady = 0;
                continue;
            }

            ComposerContentState content = await InspectComposerContentAsync(subject, paragraphs, attachmentName)
                .ConfigureAwait(false);

            if (!content.SubjectOk || !content.BodyOk)
            {
                if (!content.SubjectOk)
                {
                    await FillSubjectOnceAsync(subject).ConfigureAwait(false);
                }

                if (!content.BodyOk)
                {
                    await InsertBodyAsync(string.Join("\n\n", paragraphs)).ConfigureAwait(false);
                }

                consecutiveReady = 0;
                await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (!content.AttachmentVisible || !content.AttachmentReady)
            {
                consecutiveReady = 0;
                await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (await AnyEnabledSendButtonVisibleAsync().ConfigureAwait(false))
            {
                consecutiveReady++;

                if (consecutiveReady >= 2)
                {
                    return ComposerReadyOutcome.Ready;
                }
            }
            else
            {
                consecutiveReady = 0;
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        return await ClassifyNotReadyAsync(subject, paragraphs, attachmentName).ConfigureAwait(false);
    }

    private async Task<ComposerReadyOutcome> ClassifyNotReadyAsync(
        string subject,
        string[] paragraphs,
        string attachmentName)
    {
        ComposerContentState content = await InspectComposerContentAsync(subject, paragraphs, attachmentName)
            .ConfigureAwait(false);

        if (!content.SubjectOk)
        {
            return ComposerReadyOutcome.SubjectMissing;
        }

        if (!content.BodyOk)
        {
            return ComposerReadyOutcome.BodyMissing;
        }

        if (!content.AttachmentVisible || !content.AttachmentReady)
        {
            return ComposerReadyOutcome.AttachmentMissing;
        }

        return ComposerReadyOutcome.SendDisabled;
    }

    private async Task<bool> AnyEnabledSendButtonVisibleAsync()
    {
        IPage page = RequirePage();

        foreach (string selector in OutlookComposerSelectors.SendButtons)
        {
            try
            {
                ILocator locator = page.Locator(selector).First;

                if (await locator.IsVisibleAsync().ConfigureAwait(false)
                    && await locator.IsEnabledAsync().ConfigureAwait(false))
                {
                    return true;
                }
            }
            catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
            {
                // Un selector que esta pantalla no usa: se prueba el siguiente candidato.
            }
        }

        return false;
    }

    /// <summary>Comprobación explícita inmediata antes de pulsar Enviar; devuelve el motivo si falta algo.</summary>
    private async Task<string?> VerifyBeforeSendAsync(
        string subject,
        string[] paragraphs,
        string attachmentName)
    {
        ComposerContentState content = await InspectComposerContentAsync(subject, paragraphs, attachmentName)
            .ConfigureAwait(false);

        if (!content.SubjectOk)
        {
            return EmailSendText.SubjectFailureReason;
        }

        if (!content.BodyOk)
        {
            return EmailSendText.BodyFailureReason;
        }

        if (!content.AttachmentVisible || !content.AttachmentReady)
        {
            return EmailSendText.AttachmentFailureReason;
        }

        return null;
    }

    /// <summary>
    /// S95/T43 y evidencia del modal «Please wait to send»: tras pulsar Enviar se espera el cierre; si aparece
    /// ese modal se pulsa OK y se devuelve Retry para esperar a que Send vuelva a estar habilitado y reintentar.
    /// </summary>
    private async Task<SendAttemptOutcome> WaitAfterSendAsync(CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await AnyVisibleAsync(LoginMarkers).ConfigureAwait(false))
            {
                return SendAttemptOutcome.SessionExpired;
            }

            if (await AnyVisibleAsync(OutlookComposerSelectors.WaitToSendMarkers).ConfigureAwait(false))
            {
                await CloseWaitToSendDialogAsync().ConfigureAwait(false);
                return SendAttemptOutcome.Retry;
            }

            if (!await AnyVisibleAsync(OutlookComposerSelectors.SubjectFields).ConfigureAwait(false))
            {
                return SendAttemptOutcome.Sent;
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        return SendAttemptOutcome.TimedOut;
    }

    /// <summary>Cierra con OK el modal «Please wait to send» / «Espere para enviar» si está visible.</summary>
    private async Task<bool> CloseWaitToSendDialogAsync()
    {
        try
        {
            if (!await AnyVisibleAsync(OutlookComposerSelectors.WaitToSendMarkers).ConfigureAwait(false))
            {
                return false;
            }

            await ClickFirstVisibleMatchAsync(OutlookComposerSelectors.WaitToSendOkButtons).ConfigureAwait(false);

            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (!await AnyVisibleAsync(OutlookComposerSelectors.WaitToSendMarkers).ConfigureAwait(false))
                {
                    break;
                }

                await Task.Delay(_sendPollInterval).ConfigureAwait(false);
            }

            return true;
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return false;
        }
    }
}
