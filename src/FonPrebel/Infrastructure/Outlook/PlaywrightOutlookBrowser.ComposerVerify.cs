using System.Text.RegularExpressions;
using FonPrebel.Application.Services;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

internal enum ComposerReadyOutcome
{
    Ready = 0,
    SubjectMissing = 1,
    BodyMissing = 2,
    AttachmentMissing = 3,
    SendDisabled = 4,
}

internal enum SendAttemptOutcome
{
    Sent = 0,
    Retry = 1,
    SessionExpired = 2,
    TimedOut = 3,
}

/// <summary>
/// S95/T43: el compositor se estabiliza tras confirmar el destinatario; Asunto y cuerpo se verifican de vuelta
/// y se reintentan hasta el plazo; antes de Enviar se comprueba Asunto, cuerpo, adjunto visible y cargado, y
/// Send habilitado en dos sondeos seguidos. El modal «Please wait to send» se cierra con OK y se reintenta.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    private readonly record struct ComposerContentState(
        bool SubjectOk,
        bool BodyOk,
        bool AttachmentVisible,
        bool AttachmentReady);

    /// <summary>Espera a que el campo Asunto se vea en dos sondeos seguidos antes de llenar nada.</summary>
    private async Task<bool> WaitComposerStableAsync(CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);
        int consecutive = 0;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await IsSubjectFieldVisibleAsync().ConfigureAwait(false))
            {
                consecutive++;

                if (consecutive >= 2)
                {
                    return true;
                }
            }
            else
            {
                consecutive = 0;
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    private async Task<bool> IsSubjectFieldVisibleAsync() =>
        await AnyVisibleAsync(OutlookComposerSelectors.SubjectFields).ConfigureAwait(false);

    /// <summary>
    /// S95/T43: llena Asunto y cuerpo verificando de vuelta; si el re-render los borra o el campo desaparece,
    /// reintenta hasta el plazo y devuelve qué falta.
    /// </summary>
    private async Task<ComposerReadyOutcome> FillComposerContentAsync(
        string subject,
        string[] paragraphs,
        CancellationToken cancellationToken)
    {
        string first = paragraphs[0];
        string last = paragraphs[^1];
        string body = string.Join("\n\n", paragraphs);
        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!await IsSubjectEqualToAsync(subject).ConfigureAwait(false))
            {
                await FillSubjectOnceAsync(subject).ConfigureAwait(false);
            }

            bool subjectOk = await IsSubjectEqualToAsync(subject).ConfigureAwait(false);

            if (!await IsBodyCompleteAsync(first, last).ConfigureAwait(false))
            {
                await InsertBodyAsync(body).ConfigureAwait(false);
            }

            bool bodyOk = await IsBodyCompleteAsync(first, last).ConfigureAwait(false);
            subjectOk = await IsSubjectEqualToAsync(subject).ConfigureAwait(false);

            if (subjectOk && bodyOk)
            {
                return ComposerReadyOutcome.Ready;
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        bool finalSubject = await IsSubjectEqualToAsync(subject).ConfigureAwait(false);

        return finalSubject ? ComposerReadyOutcome.BodyMissing : ComposerReadyOutcome.SubjectMissing;
    }

    private async Task<bool> FillSubjectOnceAsync(string subject)
    {
        bool filled = await ActOnFirstVisibleAsync(
            OutlookComposerSelectors.SubjectFields,
            locator => locator.FillAsync(
                subject,
                new LocatorFillOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }))
            .ConfigureAwait(false);

        if (filled && await IsSubjectEqualToAsync(subject).ConfigureAwait(false))
        {
            return true;
        }

        return await TypeSubjectWithKeyboardAsync(subject).ConfigureAwait(false);
    }

    /// <summary>
    /// S109/T57: cuando <c>FillAsync</c> no persiste (React/Outlook revierte el llenado), se escribe el Asunto
    /// con teclado real sobre el primer campo visible: clic, Control+A, Backspace y tecleo carácter a carácter,
    /// y se verifica de vuelta. El plazo y los intentos siguen siendo los del bucle que llama.
    /// </summary>
    private async Task<bool> TypeSubjectWithKeyboardAsync(string subject)
    {
        ILocator? field = await FindFirstVisibleAsync(OutlookComposerSelectors.SubjectFields).ConfigureAwait(false);

        if (field is null)
        {
            return false;
        }

        try
        {
            await field.ClickAsync(
                new LocatorClickOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);
            await field.PressAsync(
                "Control+A",
                new LocatorPressOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);
            await field.PressAsync(
                "Backspace",
                new LocatorPressOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);
            await field.PressSequentiallyAsync(
                subject,
                new LocatorPressSequentiallyOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return false;
        }

        return await IsSubjectEqualToAsync(subject).ConfigureAwait(false);
    }

    private async Task<bool> IsSubjectEqualToAsync(string subject)
    {
        // S108/T56: el campo normaliza el texto (FieldTextScript colapsa espacios y recorta) y el nombre del
        // jubilado puede traer espacios dobles o saltos; se comparan los dos lados normalizados y se mira
        // cualquier coincidencia visible, no sólo la primera del DOM.
        string expected = CollapseWhitespace(subject);

        return await TryEachVisibleMatchAsync(
            OutlookComposerSelectors.SubjectFields,
            async (_, field) =>
            {
                string actual = await field.EvaluateAsync<string>(FieldTextScript).ConfigureAwait(false)
                    ?? string.Empty;

                return string.Equals(CollapseWhitespace(actual), expected, StringComparison.Ordinal);
            }).ConfigureAwait(false);
    }

    private async Task<bool> IsBodyCompleteAsync(string first, string last)
    {
        string firstText = CollapseWhitespace(first);
        string lastText = CollapseWhitespace(last);

        return await TryEachVisibleMatchAsync(
            OutlookComposerSelectors.BodyFields,
            async (_, field) =>
            {
                string text = await field.EvaluateAsync<string>(FieldTextScript).ConfigureAwait(false)
                    ?? string.Empty;
                string normalized = CollapseWhitespace(text);

                return normalized.Contains(firstText, StringComparison.Ordinal)
                    && normalized.Contains(lastText, StringComparison.Ordinal);
            }).ConfigureAwait(false);
    }

    private static string CollapseWhitespace(string? text) =>
        Regex.Replace(text ?? string.Empty, @"\s+", " ").Trim();

    private async Task<ComposerContentState> InspectComposerContentAsync(
        string subject,
        string[] paragraphs,
        string attachmentName)
    {
        bool subjectOk = await IsSubjectEqualToAsync(subject).ConfigureAwait(false);
        bool bodyOk = await IsBodyCompleteAsync(paragraphs[0], paragraphs[^1]).ConfigureAwait(false);
        bool attachmentVisible = await IsAttachmentVisibleAsync(attachmentName).ConfigureAwait(false);
        bool attachmentReady = attachmentVisible
            && await IsAttachmentReadyAsync(attachmentName).ConfigureAwait(false);

        return new ComposerContentState(subjectOk, bodyOk, attachmentVisible, attachmentReady);
    }
}
