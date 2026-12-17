using System.IO;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>Resultado de intentar pulsar «Enviar» en el compositor.</summary>
internal enum SendButtonClickResult
{
    Clicked = 0,
    Disabled = 1,
    NotFound = 2,
}

/// <summary>
/// S93/T41 y S95/T43: piezas del compositor de Outlook web que necesitan esperar y comprobar el DOM: el
/// adjunto correcto visible y cargado, el cuerpo en párrafos, el botón «Enviar» habilitado y la recuperación
/// de la bandeja actual.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    // S95/T43: sólo cuenta un adjunto REALMENTE visible: display/visibility, getClientRects y ningún ancestro
    // que lo oculte. Sólo atributos y textos cortos: nunca el cuerpo ni secretos.
    private const string AttachmentVisibleScript = """
        // attachment
        (name) => {
          const wanted = String(name || '').trim().toLowerCase();
          if (!wanted) return false;
          const isVisible = (el) => {
            if (!el) return false;
            let node = el;
            while (node && node.nodeType === 1) {
              const style = window.getComputedStyle(node);
              if (style && (style.display === 'none' || style.visibility === 'hidden' || style.visibility === 'collapse')) return false;
              if (node.hasAttribute && (node.hasAttribute('hidden') || node.getAttribute('aria-hidden') === 'true')) return false;
              node = node.parentElement;
            }
            if (typeof el.getClientRects === 'function' && el.getClientRects().length === 0) return false;
            return true;
          };
          const nodes = document.querySelectorAll(
            '[aria-label], [title], [role="listitem"], [role="option"], [data-automationid*="attachment" i]'
          );
          for (const el of nodes) {
            if (!isVisible(el)) continue;
            for (const attr of ['aria-label', 'title']) {
              const value = el.getAttribute(attr);
              if (value && value.toLowerCase().includes(wanted)) return true;
            }
            const text = (el.textContent || '').replace(/\s+/g, ' ').trim();
            if (text.length > 0 && text.length <= 300 && text.toLowerCase().includes(wanted)) return true;
          }
          return false;
        }
        """;

    // S95/T43: el adjunto visible ya terminó de cargar: su ficha no tiene indicador de progreso ni aria-busy.
    private const string AttachmentReadyScript = """
        // attachment-ready
        (name) => {
          const wanted = String(name || '').trim().toLowerCase();
          if (!wanted) return false;
          const isVisible = (el) => {
            if (!el) return false;
            let node = el;
            while (node && node.nodeType === 1) {
              const style = window.getComputedStyle(node);
              if (style && (style.display === 'none' || style.visibility === 'hidden' || style.visibility === 'collapse')) return false;
              if (node.hasAttribute && (node.hasAttribute('hidden') || node.getAttribute('aria-hidden') === 'true')) return false;
              node = node.parentElement;
            }
            if (typeof el.getClientRects === 'function' && el.getClientRects().length === 0) return false;
            return true;
          };
          const hasProgress = (node) => {
            if (!node || node.nodeType !== 1) return false;
            if (node.getAttribute && node.getAttribute('aria-busy') === 'true') return true;
            if (!node.querySelectorAll) return false;
            const progress = node.querySelectorAll(
              '[role="progressbar"], progress, [aria-busy="true"], ' +
              '[data-automationid*="progress" i], [data-icon-name*="progress" i]'
            );
            for (const item of progress) {
              if (isVisible(item)) return true;
            }
            return false;
          };
          const isBusy = (el) => {
            if (hasProgress(el)) return true;
            const tile = el.closest
              ? el.closest('[role="listitem"], [role="option"], [data-automationid*="attachment" i]')
              : null;
            if (tile && tile !== el && hasProgress(tile)) return true;
            return !!(el.parentElement && hasProgress(el.parentElement));
          };
          const nodes = document.querySelectorAll(
            '[aria-label], [title], [role="listitem"], [role="option"], [data-automationid*="attachment" i]'
          );
          for (const el of nodes) {
            if (!isVisible(el)) continue;
            let matches = false;
            for (const attr of ['aria-label', 'title']) {
              const value = el.getAttribute(attr);
              if (value && value.toLowerCase().includes(wanted)) matches = true;
            }
            const text = (el.textContent || '').replace(/\s+/g, ' ').trim();
            if (text.length > 0 && text.length <= 300 && text.toLowerCase().includes(wanted)) matches = true;
            if (matches && !isBusy(el)) return true;
          }
          return false;
        }
        """;

    private async Task<bool> IsAttachmentVisibleAsync(string fileName)
    {
        try
        {
            return await RequirePage().EvaluateAsync<bool>(AttachmentVisibleScript, fileName).ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return false;
        }
    }

    private async Task<bool> IsAttachmentReadyAsync(string fileName)
    {
        try
        {
            return await RequirePage().EvaluateAsync<bool>(AttachmentReadyScript, fileName).ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return false;
        }
    }

    /// <summary>
    /// S93/T41 y S95/T43: adjunta el PDF con el control de archivos que admite PDF (no el de imágenes del
    /// editor), lo vuelve a buscar tras pulsar Adjuntar si hace falta y espera a que la ficha esté visible y cargada.
    /// </summary>
    private async Task<bool> AttachPdfAsync(string attachmentPath, CancellationToken cancellationToken)
    {
        string fileName = Path.GetFileName(attachmentPath);

        if (!await TryAttachToSuitableInputAsync(attachmentPath, cancellationToken).ConfigureAwait(false))
        {
            await ClickFirstVisibleAsync(OutlookComposerSelectors.AttachButtons).ConfigureAwait(false);

            if (!await WaitAndAttachToSuitableInputAsync(attachmentPath, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }
        }

        return await WaitForAttachmentReadyAsync(fileName, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> WaitAndAttachToSuitableInputAsync(string attachmentPath, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await TryAttachToSuitableInputAsync(attachmentPath, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    private async Task<bool> TryAttachToSuitableInputAsync(string attachmentPath, CancellationToken cancellationToken)
    {
        IPage page = RequirePage();
        ILocator inputs = page.Locator(OutlookComposerSelectors.FileInputSelector);
        int count = await inputs.CountAsync().ConfigureAwait(false);

        if (count <= 0)
        {
            return false;
        }

        List<string?> accepts = [];

        for (int index = 0; index < count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ILocator input = inputs.Nth(index);
            accepts.Add(await input.GetAttributeAsync("accept").ConfigureAwait(false));
        }

        int chosen = OutlookAttachmentInput.SelectFileInput(accepts);

        if (chosen < 0)
        {
            return false;
        }

        await inputs.Nth(chosen).SetInputFilesAsync(attachmentPath).ConfigureAwait(false);

        return true;
    }

    private async Task<bool> WaitForAttachmentReadyAsync(string fileName, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await IsAttachmentReadyAsync(fileName).ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>
    /// S93/T41: escribe el cuerpo en párrafos reales: el primero con <c>FillAsync</c> y cada uno de los
    /// siguientes con Enter sobre el propio editor y <c>InsertText</c>, con el foco puesto por el locator.
    /// </summary>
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

                    await locator.ClickAsync(
                        new LocatorClickOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);

                    return SendButtonClickResult.Clicked;
                }
            }
            catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
            {
                // Un selector que esta pantalla no usa: se prueba el siguiente.
            }
        }

        return sawDisabled ? SendButtonClickResult.Disabled : SendButtonClickResult.NotFound;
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
