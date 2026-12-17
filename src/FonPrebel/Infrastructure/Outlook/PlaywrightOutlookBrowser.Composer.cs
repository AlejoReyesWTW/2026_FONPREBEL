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
/// S93/T41: piezas del compositor de Outlook web que necesitan esperar y comprobar el DOM: el adjunto correcto
/// confirmado en el compositor, el cuerpo en párrafos, el destinatario confirmado, el botón «Enviar» habilitado
/// y la recuperación de la bandeja tras un envío que no cerró el compositor.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    // Sólo atributos y textos cortos: el nombre del PDF o del chip del destinatario, nunca el cuerpo ni secretos.
    private const string AttachmentVisibleScript = """
        // attachment
        (name) => {
          const wanted = String(name || '').trim().toLowerCase();
          if (!wanted) return false;
          const nodes = document.querySelectorAll(
            '[aria-label], [title], [role="listitem"], [role="option"], [data-automationid*="attachment" i]'
          );
          for (const el of nodes) {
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

    /// <summary>
    /// S93/T41: adjunta el PDF con el control de archivos que admite PDF (no el de imágenes del editor), lo
    /// vuelve a buscar tras pulsar Adjuntar si hace falta y espera a que el nombre aparezca en el compositor.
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

        return await WaitForAttachmentVisibleAsync(fileName, cancellationToken).ConfigureAwait(false);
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

    private async Task<bool> WaitForAttachmentVisibleAsync(string fileName, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (await RequirePage().EvaluateAsync<bool>(AttachmentVisibleScript, fileName).ConfigureAwait(false))
                {
                    return true;
                }
            }
            catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
            {
                // La página pudo estar repintando el chip: se vuelve a mirar en el siguiente sondeo.
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>
    /// S93/T41: escribe el cuerpo en párrafos reales: el primero con <c>FillAsync</c> y cada uno de los
    /// siguientes tras dos Enter con <c>InsertText</c>, para que Outlook no lo deje en un bloque único.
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
                    await locator.PressAsync("Enter").ConfigureAwait(false);
                    await locator.PressAsync("Enter").ConfigureAwait(false);
                    await RequirePage().Keyboard.InsertTextAsync(paragraphs[index]).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
    }

    /// <summary>
    /// S94/T42: busca un botón «Enviar» visible y habilitado entre todos los candidatos; si todos los visibles
    /// están deshabilitados, espera y reintenta durante el plazo acotado del paso antes de rendirse.
    /// </summary>
    private async Task<SendButtonClickResult> ClickSendButtonAsync(CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            SendButtonClickResult attempt = await TryClickEnabledSendButtonAsync().ConfigureAwait(false);

            if (attempt != SendButtonClickResult.Disabled)
            {
                return attempt;
            }

            if (DateTime.UtcNow >= deadline)
            {
                return SendButtonClickResult.Disabled;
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
                ILocator locator = page.Locator(selector).First;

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
            catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
            {
                // Un selector que esta pantalla no usa: se prueba el siguiente.
            }
        }

        return sawDisabled ? SendButtonClickResult.Disabled : SendButtonClickResult.NotFound;
    }

    /// <summary>
    /// S93/T41 (R4-001): tras un envío que no cerró el compositor no se pulsa Descartar; se navega de vuelta a
    /// la bandeja para que el siguiente destinatario encuentre el botón de redactar.
    /// </summary>
    private async Task RecoverMailboxAsync()
    {
        try
        {
            IPage page = RequirePage();
            await page.GotoAsync(
                OutlookMailUrl,
                new PageGotoOptions
                {
                    WaitUntil = WaitUntilState.DOMContentLoaded,
                    Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds,
                }).ConfigureAwait(false);

            for (int attempt = 0; attempt < 6 && await IsComposerOpenAsync().ConfigureAwait(false); attempt++)
            {
                await Task.Delay(_sendPollInterval).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            // La bandeja pudo tardar o la ventana cambiar: el motivo original del fallo manda.
        }
    }
}
