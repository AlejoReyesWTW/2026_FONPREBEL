using System.IO;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>Resultado de intentar pulsar «Enviar» en el compositor.</summary>
internal enum SendButtonClickResult
{
    Clicked = 0,
    Disabled = 1,
    NotFound = 2,

    /// <summary>S109/T57: había un Enviar visible y habilitado, pero el clic no se pudo completar.</summary>
    ClickFailed = 3,
}

/// <summary>
/// S93/T41 y S95/T43: piezas del compositor de Outlook web que necesitan esperar y comprobar el DOM: el
/// adjunto correcto visible y cargado, el cuerpo en párrafos, el botón «Enviar» habilitado y la recuperación
/// de la bandeja actual.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    private async Task<bool> InsertBodyAsync(string body)
    {
        string[] paragraphs = OutlookEmailBody.SplitParagraphs(body);

        if (paragraphs.Length == 0)
        {
            paragraphs = [body ?? string.Empty];
        }

        return await ActOnFirstVisibleAsync(
            OutlookComposerSelectors.BodyFields,
            async locator =>
            {
                await locator.FillAsync(
                    paragraphs[0],
                    new LocatorFillOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);

                for (int index = 1; index < paragraphs.Length; index++)
                {
                    await locator.PressAsync(
                        "Enter",
                        new LocatorPressOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);
                    await locator.PressAsync(
                        "Enter",
                        new LocatorPressOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);
                    await RequirePage().Keyboard.InsertTextAsync(paragraphs[index]).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
    }

    /// <summary>
    /// S94/T42 y S95/T43: busca un botón «Enviar» visible y habilitado entre todos los candidatos; si todos
    /// están deshabilitados, cierra antes cualquier modal de espera y reintenta durante el plazo acotado.
    /// </summary>
    private async Task<SendButtonClickResult> ClickSendButtonAsync(CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);
        SendButtonClickResult last = SendButtonClickResult.NotFound;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await CloseWaitToSendDialogAsync().ConfigureAwait(false);

            SendButtonClickResult attempt = await TryClickEnabledSendButtonAsync().ConfigureAwait(false);

            if (attempt == SendButtonClickResult.Clicked)
            {
                return attempt;
            }

            last = attempt;

            if (DateTime.UtcNow >= deadline)
            {
                return last;
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<SendButtonClickResult> TryClickEnabledSendButtonAsync()
    {
        IPage page = RequirePage();
        bool sawDisabled = false;
        bool clickFailed = false;

        foreach (string selector in OutlookComposerSelectors.SendButtons)
        {
            try
            {
                ILocator all = page.Locator(selector);
                int count = await all.CountAsync().ConfigureAwait(false);

                for (int index = 0; index < Math.Min(count, 40); index++)
                {
                    ILocator locator = all.Nth(index);

                    if (!await locator.IsVisibleAsync().ConfigureAwait(false))
                    {
                        continue;
                    }

                    if (!await locator.IsEnabledAsync().ConfigureAwait(false))
                    {
                        sawDisabled = true;
                        continue;
                    }

                    try
                    {
                        await locator.ClickAsync(
                            new LocatorClickOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);

                        return SendButtonClickResult.Clicked;
                    }
                    catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
                    {
                        // S109/T57: el clic pudo cerrar el compositor (envío aceptado) o fallar sobre un Enviar
                        // real; no se abandona el resto de candidatos por esta excepción.
                        clickFailed = true;

                        if (await IsComposerClosedAsync().ConfigureAwait(false))
                        {
                            return SendButtonClickResult.Clicked;
                        }
                    }
                }
            }
            catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
            {
                // Un selector que esta pantalla no usa: se prueba el siguiente.
            }
        }

        if (clickFailed)
        {
            return SendButtonClickResult.ClickFailed;
        }

        return sawDisabled ? SendButtonClickResult.Disabled : SendButtonClickResult.NotFound;
    }

    /// <summary>
    /// S109/T57: tras un clic de Enviar que lanzó excepción, dice si el compositor ya se cerró (el envío pudo
    /// ser aceptado). Si la página no deja leer el estado, se responde que sigue abierto.
    /// </summary>
    private async Task<bool> IsComposerClosedAsync()
    {
        try
        {
            return !await IsComposerOpenAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return false;
        }
    }

    /// <summary>
    /// S93/T41 (R4-001) y S95/T43: recupera la bandeja en el host actual (esquema y host de la URL abierta),
    /// cerrando antes cualquier modal de espera, y verifica que el compositor quede cerrado.
    /// </summary>
    private async Task RecoverMailboxAsync()
    {
        try
        {
            await CloseWaitToSendDialogAsync().ConfigureAwait(false);
            IPage page = RequirePage();
            await page.GotoAsync(
                CurrentMailboxUrl(),
                new PageGotoOptions
                {
                    WaitUntil = WaitUntilState.DOMContentLoaded,
                    Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds,
                }).ConfigureAwait(false);

            DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);

            while (DateTime.UtcNow < deadline && await IsComposerOpenAsync().ConfigureAwait(false))
            {
                await Task.Delay(_sendPollInterval).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            // La bandeja pudo tardar o la ventana cambiar: el motivo original del fallo manda.
        }
    }

    private string CurrentMailboxUrl()
    {
        try
        {
            string? url = RequirePage().Url;

            if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
                && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
                && !string.IsNullOrWhiteSpace(uri.Host))
            {
                return $"{uri.Scheme}://{uri.Host}/mail/";
            }
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception)
            || exception is InvalidOperationException)
        {
            // Sin URL legible queda la bandeja por omisión.
        }

        return OutlookMailUrl;
    }
}
