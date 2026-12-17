using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S94/T42 y S96/T44: el destinatario del compositor de Outlook web se escribe con teclado real y sólo queda
/// confirmado cuando hay un chip real, el campo Para queda vacío por su <c>value</c> o el botón Enviar está
/// visible y habilitado. Si hay una sugerencia visible con el correo exacto se pulsa; si no, se pulsa Enter.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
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
    /// S96/T44: pulsa la sugerencia visible que contiene el correo exacto o, si no aparece, pulsa Enter una vez
    /// y espera la confirmación. Si hace falta reintenta con Enter sobre el campo sin clic, luego un solo Tab y
    /// espera sin pulsar Enter después de Tab; al confirmar cierra el desplegable de sugerencias si sigue abierto.
    /// </summary>
    private async Task<bool> ConfirmRecipientAsync(
        string email,
        string[] fieldSelectors,
        CancellationToken cancellationToken)
    {
        bool acted;

        if (await TryClickExactRecipientSuggestionAsync(email).ConfigureAwait(false))
        {
            acted = true;
        }
        else
        {
            acted = await PressRecipientKeyAsync(fieldSelectors, "Enter").ConfigureAwait(false);
        }

        if (!acted)
        {
            return false;
        }

        DateTime deadline = DateTime.UtcNow.Add(_sendStepTimeout);
        bool retriedEnter = false;
        bool retriedTab = false;
        bool waitedOnce = false;
        RecipientCheck check = default;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            check = await InspectRecipientAsync(email, fieldSelectors).ConfigureAwait(false);

            if (check.Confirmed)
            {
                await DismissRecipientSuggestionsIfOpenAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }

            if (waitedOnce)
            {
                if (!retriedEnter)
                {
                    await PressRecipientKeyAsync(fieldSelectors, "Enter").ConfigureAwait(false);
                    retriedEnter = true;
                }
                else if (!retriedTab)
                {
                    // S96/T44: nunca se hace clic dentro del campo ni se pulsa Enter después de Tab.
                    await PressRecipientKeyAsync(fieldSelectors, "Tab").ConfigureAwait(false);
                    retriedTab = true;
                }
            }

            waitedOnce = true;
            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        check = await InspectRecipientAsync(email, fieldSelectors).ConfigureAwait(false);

        if (check.Confirmed)
        {
            await DismissRecipientSuggestionsIfOpenAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }

        LogRecipientDiagnostic(check);
        return false;
    }

    private async Task<bool> PressRecipientKeyAsync(string[] fieldSelectors, string key) =>
        await ActOnFirstVisibleAsync(
            fieldSelectors,
            locator => locator.PressAsync(
                key,
                new LocatorPressOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }))
            .ConfigureAwait(false);

    private async Task<bool> TryClickExactRecipientSuggestionAsync(string email)
    {
        if (!await HasExactRecipientSuggestionAsync(email).ConfigureAwait(false))
        {
            return false;
        }

        return await ActOnFirstVisibleAsync(
            OutlookComposerSelectors.RecipientSuggestionOptions(email),
            locator => locator.ClickAsync(
                new LocatorClickOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds }))
            .ConfigureAwait(false);
    }
}
