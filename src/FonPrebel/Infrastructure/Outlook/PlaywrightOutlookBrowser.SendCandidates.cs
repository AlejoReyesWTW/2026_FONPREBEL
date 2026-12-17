using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S108/T56 y S110/T58: barrido de los candidatos de Enviar con el filtro que descarta «New email» y hit-test
/// que dice si el centro de Enviar recibe el fondo modal de un diálogo. Vive aparte para respetar el límite de
/// líneas de S2.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    // S110/T58: mismo filtro que el barrido de C# pero sobre el DOM real; devuelve sólo un booleano, así que no
    // arrastra contenido del correo al diagnóstico.
    private const string SendBlockedByOverlayScript = """
        /* s110-send-blocked */
        () => {
          const collapse = (value) => String(value == null ? '' : value).replace(/\s+/g, ' ').trim();
          const isVisible = (el) => {
            if (!el) return false;
            const rect = el.getBoundingClientRect();
            if (!rect || rect.width <= 0 || rect.height <= 0) return false;
            const view = el.ownerDocument && el.ownerDocument.defaultView;
            const style = view && view.getComputedStyle ? view.getComputedStyle(el) : null;
            if (style && (style.display === 'none' || style.visibility === 'hidden' || style.opacity === '0')) return false;
            return true;
          };
          const excluded = [
            'new email', 'new message', 'new mail', 'nuevo correo', 'nuevo mensaje', 'redactar', 'compose'
          ];
          const isSend = (el) => {
            const aria = collapse(el.getAttribute('aria-label')).toLowerCase();
            const text = collapse(el.textContent).toLowerCase();
            const values = [aria, collapse(el.getAttribute('title')).toLowerCase(), text];
            for (const value of values) {
              for (const word of excluded) {
                if (value.indexOf(word) >= 0) return false;
              }
            }
            return aria === 'send' || aria === 'enviar' || text === 'send' || text === 'enviar';
          };
          let buttons = [];
          try {
            buttons = Array.from(document.querySelectorAll(
              'button, [role="button"], [id$="__primaryActionButton"], [class*="SplitButton__primaryActionButton"]'));
          } catch (error) { buttons = []; }
          for (const el of buttons) {
            if (!isVisible(el) || !isSend(el)) continue;
            if (el.disabled || el.getAttribute('aria-disabled') === 'true') continue;
            const rect = el.getBoundingClientRect();
            const top = document.elementFromPoint(rect.left + rect.width / 2, rect.top + rect.height / 2);
            if (!top || top === el || el.contains(top) || top.contains(el)) continue;
            const cls = typeof top.className === 'string' ? top.className : '';
            const role = collapse(top.getAttribute('role')).toLowerCase();
            const descriptor = (cls + ' ' + role + ' ' + String(top.tagName || '')).toLowerCase();
            if (descriptor.indexOf('dialogsurface') >= 0 || descriptor.indexOf('backdrop') >= 0
              || descriptor.indexOf('dialog') >= 0 || descriptor.indexOf('overlay') >= 0) return true;
          }
          return false;
        }
        """;

    /// <summary>S110/T58: el hit-test del DOM real dice si un diálogo o su fondo tapa el centro de Enviar.</summary>
    private async Task<bool> IsSendBlockedByOverlayAsync()
    {
        try
        {
            return await RequirePage().EvaluateAsync<bool>(SendBlockedByOverlayScript).ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return false;
        }
    }

    /// <summary>
    /// S108/T56 y S110/T58: recorre TODAS las coincidencias visibles de cada candidato de Enviar, descarta las
    /// que son «New email» y dice si alguna queda habilitada.
    /// </summary>
    private async Task<bool> AnyEnabledSendButtonVisibleAsync() =>
        await TryEachVisibleMatchAsync(
            OutlookComposerSelectors.SendButtons,
            async (selector, locator) => await IsAllowedSendCandidateAsync(selector, locator).ConfigureAwait(false)
                && await locator.IsEnabledAsync().ConfigureAwait(false)).ConfigureAwait(false);

    /// <summary>Dice si hay algún candidato de Enviar visible que no sea «New email» ni otro botón de redactar.</summary>
    private async Task<bool> AnyVisibleSendButtonAsync() =>
        await TryEachVisibleMatchAsync(
            OutlookComposerSelectors.SendButtons,
            (selector, locator) => IsAllowedSendCandidateAsync(selector, locator)).ConfigureAwait(false);

    /// <summary>S110/T58: lee aria-label, title y texto del control y aplica el filtro de Enviar.</summary>
    private async Task<bool> IsAllowedSendCandidateAsync(string selector, ILocator locator)
    {
        string? ariaLabel = await ReadAttributeAsync(locator, "aria-label").ConfigureAwait(false);
        string? title = await ReadAttributeAsync(locator, "title").ConfigureAwait(false);
        string? text = await ReadTextAsync(locator).ConfigureAwait(false);

        return OutlookComposerSelectors.IsSendCandidateAllowed(selector, ariaLabel, title, text);
    }

    private static async Task<string?> ReadAttributeAsync(ILocator locator, string attribute)
    {
        try
        {
            return await locator.GetAttributeAsync(attribute).ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return null;
        }
    }

    private static async Task<string?> ReadTextAsync(ILocator locator)
    {
        try
        {
            return await locator.TextContentAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return null;
        }
    }
}
