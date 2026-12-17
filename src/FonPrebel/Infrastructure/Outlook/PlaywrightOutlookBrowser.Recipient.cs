using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S94/T42: el destinatario del compositor de Outlook web se escribe con teclado real y sólo queda confirmado
/// cuando el campo Para/To se vacía o aparece una ficha/chip real de destinatario.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    // Sólo fichas reales: nunca el texto que vive dentro del campo editable (input, textarea o contenteditable).
    private const string RecipientChipScript = """
        // recipient
        (email) => {
          const wanted = String(email || '').trim().toLowerCase();
          if (!wanted) return false;
          const inField = (el) => {
            if (!el) return false;
            const tag = (el.tagName || '').toLowerCase();
            if (tag === 'input' || tag === 'textarea') return true;
            if (el.isContentEditable) return true;
            return !!(el.closest && el.closest('[contenteditable="true"]'));
          };
          const matches = (value) =>
            typeof value === 'string' && value.toLowerCase().includes(wanted);
          const nodes = document.querySelectorAll(
            '[role="token"], [role="option"], [role="listitem"], ' +
            '[data-automationid*="token" i], [data-automationid*="recipient" i], [data-automationid*="chip" i], ' +
            'button[aria-label], button[title]'
          );
          for (const el of nodes) {
            if (inField(el)) continue;
            for (const attr of ['aria-label', 'title']) {
              if (matches(el.getAttribute(attr))) return true;
            }
            const role = (el.getAttribute('role') || '').toLowerCase();
            const id = (el.getAttribute('data-automationid') || '').toLowerCase();
            if (role === 'token' || role === 'option' || role === 'listitem'
                || id.includes('token') || id.includes('recipient') || id.includes('chip')) {
              const text = (el.textContent || '').replace(/\s+/g, ' ').trim();
              if (text.length > 0 && text.length <= 200 && text.toLowerCase().includes(wanted)) return true;
            }
          }
          return false;
        }
        """;

    private const string FieldTextScript =
        "el => ((el.value ?? el.textContent ?? '') + '').replace(/\\s+/g, ' ').trim()";

    /// <summary>
    /// S94/T42: localiza el primer campo visible de To/Para, hace clic, lo limpia y escribe el correo con
    /// <c>PressSequentiallyAsync</c> para que Outlook reciba los eventos de teclado reales.
    /// </summary>
    private async Task<bool> TypeRecipientAsync(string email, string[] fieldSelectors)
    {
        return await ActOnFirstVisibleAsync(
            fieldSelectors,
            async locator =>
            {
                await locator.ClickAsync(
                    new LocatorClickOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);
                await ClearRecipientFieldAsync(locator).ConfigureAwait(false);
                await locator.PressSequentiallyAsync(
                    email,
                    new LocatorPressSequentiallyOptions
                    {
                        Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds,
                    }).ConfigureAwait(false);
            }).ConfigureAwait(false);
    }

    private static async Task ClearRecipientFieldAsync(ILocator locator)
    {
        LocatorPressOptions options = new() { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds };
        await locator.PressAsync("Control+A", options).ConfigureAwait(false);
        await locator.PressAsync("Backspace", options).ConfigureAwait(false);
    }

    /// <summary>
    /// S94/T42: pulsa Enter, espera la confirmación (campo vacío o chip real) y, si el campo no se vacía,
    /// prueba Tab/Enter una vez más antes de fallar.
    /// </summary>
    private async Task<bool> ConfirmRecipientAsync(
        string email,
        string[] fieldSelectors,
        CancellationToken cancellationToken)
    {
        bool pressed = await ActOnFirstVisibleAsync(
            fieldSelectors,
            locator => locator.PressAsync(
                "Enter",
                new LocatorPressOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds })).ConfigureAwait(false);

        if (!pressed)
        {
            return false;
        }

        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);
        bool retried = false;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await IsRecipientConfirmedAsync(email, fieldSelectors).ConfigureAwait(false))
            {
                return true;
            }

            if (!retried)
            {
                // R4-001/S95: no se envía Enter a ciegas tras Tab; se vuelve a enfocar el campo To con el
                // locator y se pulsa Enter allí, sin riesgo de activar Enviar.
                await ActOnFirstVisibleAsync(
                    fieldSelectors,
                    async locator =>
                    {
                        await locator.PressAsync(
                            "Tab",
                            new LocatorPressOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);
                        await locator.ClickAsync(
                            new LocatorClickOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);
                        await locator.PressAsync(
                            "Enter",
                            new LocatorPressOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }).ConfigureAwait(false);
                    }).ConfigureAwait(false);
                retried = true;
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        return await IsRecipientConfirmedAsync(email, fieldSelectors).ConfigureAwait(false);
    }

    private async Task<bool> IsRecipientConfirmedAsync(string email, string[] fieldSelectors)
    {
        IPage page = RequirePage();

        try
        {
            if (await page.EvaluateAsync<bool>(RecipientChipScript, email).ConfigureAwait(false))
            {
                return true;
            }
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            // Sin chip legible: se mira si el campo se vació.
        }

        foreach (string selector in fieldSelectors)
        {
            try
            {
                ILocator field = page.Locator(selector).First;

                if (!await field.IsVisibleAsync().ConfigureAwait(false))
                {
                    continue;
                }

                string text = await field.EvaluateAsync<string>(FieldTextScript).ConfigureAwait(false)
                    ?? string.Empty;

                return text.Length == 0;
            }
            catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
            {
                // El campo cambió mientras se leía: se prueba el siguiente candidato.
            }
        }

        return false;
    }
}
