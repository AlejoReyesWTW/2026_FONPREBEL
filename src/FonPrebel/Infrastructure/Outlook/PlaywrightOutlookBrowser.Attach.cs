using System.IO;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S108/T56: adjunto del PDF en el compositor de Outlook web. Si el input de archivo directo no esta en la
/// pagina, el clip abre un menu y la opcion «Browse this computer» dispara el selector nativo (FileChooser).
/// Vive aparte para respetar el limite de lineas de S2.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    /// <summary>
    /// S127/T72: tope de pulsaciones de la opción del menú del clip: la primera y un solo reintento tras una
    /// espera. Sin tope, un menú que nunca entrega el selector nativo se vuelve a pulsar en cada sondeo y consume
    /// el plazo del paso a ciegas.
    /// </summary>
    private const int MaxClipMenuClicks = 2;

    private const string AttachmentDiagnosticNotTried = "Adjunto: sin intento";

    private const string AttachmentDiagnosticDirectInput = "Adjunto: inputDirecto=si | clics=0";

    /// <summary>S127/T72: resultado de pulsar la opción del menú del clip.</summary>
    private enum ClipMenuOutcome
    {
        NoMenu = 0,         // la opción de explorar el equipo no está visible: no hubo menú que pulsar
        ChooserMissing = 1, // el menú estaba visible y se pulsó, pero el selector nativo no llegó
        AttachFailed = 2,   // el selector nativo llegó, pero el PDF no se le pudo entregar
        Attached = 3,       // el PDF se entregó al selector nativo
    }

    /// <summary>
    /// S127/T72: cómo terminó el último adjunto. Lo lee el diagnóstico del envío (errores.log) para no dejar a
    /// ciegas un menú que no entrega el selector nativo.
    /// </summary>
    private string _attachmentDiagnostic = AttachmentDiagnosticNotTried;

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
    /// S93/T41, S95/T43 y S108/T56: adjunta el PDF con el control de archivos que admite PDF (no el de imágenes
    /// del editor). Si el input directo no está en la página, el clip abre un menú («Browse this computer»,
    /// OneDrive…) y la opción de explorar el equipo dispara el selector nativo: se pulsa mientras se espera el
    /// <c>FileChooser</c> de Playwright y se le entrega el PDF. Después espera a que la ficha esté visible y
    /// cargada.
    /// </summary>
    private async Task<bool> AttachPdfAsync(string attachmentPath, CancellationToken cancellationToken)
    {
        string fileName = Path.GetFileName(attachmentPath);
        _attachmentDiagnostic = AttachmentDiagnosticNotTried;

        if (!await TryAttachToSuitableInputAsync(attachmentPath, cancellationToken).ConfigureAwait(false))
        {
            await ClickFirstVisibleAsync(OutlookComposerSelectors.AttachButtons).ConfigureAwait(false);

            if (!await WaitAndAttachAsync(attachmentPath, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }
        }
        else
        {
            _attachmentDiagnostic = AttachmentDiagnosticDirectInput;
        }

        return await WaitForAttachmentReadyAsync(fileName, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// S108/T56 y S127/T72: tras pulsar el clip espera, dentro del plazo, un input de archivo directo o la opción
    /// visible del menú que abre el selector nativo. La opción del menú se pulsa como mucho
    /// <see cref="MaxClipMenuClicks"/> veces, con una espera entre la primera pulsación y el único reintento, y el
    /// resultado queda en el diagnóstico del envío.
    /// </summary>
    private async Task<bool> WaitAndAttachAsync(string attachmentPath, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);
        int clipClicks = 0;
        bool menuSeen = false;
        ClipMenuOutcome lastClipOutcome = ClipMenuOutcome.NoMenu;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await TryAttachToSuitableInputAsync(attachmentPath, cancellationToken).ConfigureAwait(false))
            {
                _attachmentDiagnostic = AttachmentDiagnostic(
                    clipClicks == 0 ? ClipMenuOutcome.Attached : lastClipOutcome,
                    menuSeen,
                    clipClicks,
                    directInput: true);

                return true;
            }

            if (clipClicks < MaxClipMenuClicks)
            {
                if (clipClicks > 0)
                {
                    // S127/T72: una espera entre la primera pulsación y su único reintento.
                    await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
                }

                lastClipOutcome = await TryAttachThroughClipMenuAsync(attachmentPath).ConfigureAwait(false);

                if (lastClipOutcome != ClipMenuOutcome.NoMenu)
                {
                    menuSeen = true;
                    clipClicks++;
                }

                if (lastClipOutcome == ClipMenuOutcome.Attached)
                {
                    _attachmentDiagnostic = AttachmentDiagnostic(
                        lastClipOutcome,
                        menuSeen: true,
                        clipClicks,
                        directInput: false);

                    return true;
                }
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        _attachmentDiagnostic = AttachmentDiagnostic(lastClipOutcome, menuSeen, clipClicks, directInput: false);

        return false;
    }

    /// <summary>
    /// S108/T56 y S127/T72: pulsa la opción visible del menú del clip («Browse this computer» / «Examinar este
    /// equipo») mientras espera el <c>FileChooser</c> de Playwright y le entrega el PDF. Devuelve qué pasó para
    /// que el diagnóstico distinga «no hay menú» de «el menú está visible pero no llegó el selector nativo».
    /// </summary>
    private async Task<ClipMenuOutcome> TryAttachThroughClipMenuAsync(string attachmentPath)
    {
        IPage page = RequirePage();
        ILocator? browse = await FindFirstVisibleAsync(OutlookComposerSelectors.AttachMenuBrowseOptions)
            .ConfigureAwait(false);

        if (browse is null)
        {
            return ClipMenuOutcome.NoMenu;
        }

        IFileChooser chooser;

        try
        {
            chooser = await page.RunAndWaitForFileChooserAsync(
                () => browse.ClickAsync(
                    new LocatorClickOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }),
                new PageRunAndWaitForFileChooserOptions { Timeout = (float)ClipChooserTimeout.TotalMilliseconds })
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            // S127/T72: el menú estaba visible y se pulsó, pero el selector nativo no llegó dentro del tope.
            return ClipMenuOutcome.ChooserMissing;
        }

        try
        {
            await chooser.SetFilesAsync(attachmentPath).ConfigureAwait(false);

            return ClipMenuOutcome.Attached;
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            // El selector nativo llegó, pero el PDF no se le pudo entregar.
            return ClipMenuOutcome.AttachFailed;
        }
    }

    /// <summary>
    /// S127/T72: lo que se espera al selector nativo tras pulsar la opción del menú. Es menor que el plazo del
    /// paso para que el único reintento quepa cuando el selector no llega.
    /// </summary>
    private TimeSpan ClipChooserTimeout =>
        _sendStepTimeout < TimeSpan.FromMilliseconds(OutlookPlaywrightWait.ActionTimeoutMilliseconds)
            ? _sendStepTimeout
            : TimeSpan.FromMilliseconds(OutlookPlaywrightWait.ActionTimeoutMilliseconds);

    /// <summary>
    /// S127/T72: línea del diagnóstico del envío que dice cómo terminó el adjunto. Sólo lleva estado del menú y
    /// conteos: nunca asunto, cuerpo, destinatario ni rutas.
    /// </summary>
    private static string AttachmentDiagnostic(ClipMenuOutcome outcome, bool menuSeen, int clipClicks, bool directInput)
    {
        if (directInput)
        {
            return $"Adjunto: inputDirecto=si | clics={clipClicks}";
        }

        if (!menuSeen)
        {
            return "Adjunto: menu=ninguno | clics=0";
        }

        if (outcome == ClipMenuOutcome.AttachFailed)
        {
            return $"Adjunto: menu=visible | selectorNativo=si | entrega=fallida | clics={clipClicks}";
        }

        string chooser = outcome == ClipMenuOutcome.Attached ? "si" : "no";

        return $"Adjunto: menu=visible | selectorNativo={chooser} | clics={clipClicks}";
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
}
