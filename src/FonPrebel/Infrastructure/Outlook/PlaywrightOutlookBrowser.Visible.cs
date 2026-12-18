using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S108/T56: barrido de coincidencias visibles. Outlook deja nodos ocultos o viejos antes del control real
/// (un Asunto oculto antes del visible, un Enviar oculto antes del primario), así que cada candidato se recorre
/// por todas sus coincidencias y no sólo por la primera del DOM. Vive aparte para respetar el límite de líneas
/// de S2.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    /// <summary>
    /// S127/T72: tope de coincidencias que se miran por selector en <see cref="TryEachVisibleMatchAsync"/>. Acota
    /// el barrido: cada coincidencia cuesta una lectura de visibilidad (y a veces un clic) del DOM, así que se
    /// mira como mucho este número por selector para que el paso no se dispare cuando Outlook deja muchos nodos
    /// ocultos o viejos con el mismo selector.
    ///
    /// Es seguro porque el control real de Outlook (el Asunto visible, el Enviar visible) aparece entre las
    /// primeras coincidencias: las que estorban son nodos ocultos de compositores anteriores. Si un cambio del DOM
    /// deja el control real más allá de este tope, el síntoma es justo «no se encontró» con el control a la vista:
    /// revisar cuántas coincidencias hay entonces antes de subir el número (y confirmar que no es un selector que
    /// ahora coincide con toda la pantalla).
    /// </summary>
    private const int MaxMatchesToScan = 40;

    /// <summary>Dice si algún candidato tiene al menos una coincidencia visible.</summary>
    private async Task<bool> AnyVisibleAsync(string[] selectors) =>
        await TryEachVisibleMatchAsync(selectors, (_, _) => Task.FromResult(true)).ConfigureAwait(false);

    /// <summary>Devuelve la primera coincidencia visible de los candidatos, o null si no hay ninguna.</summary>
    private async Task<ILocator?> FindFirstVisibleAsync(string[] selectors)
    {
        ILocator? found = null;

        await TryEachVisibleMatchAsync(
            selectors,
            (_, candidate) =>
            {
                found = candidate;
                return Task.FromResult(true);
            }).ConfigureAwait(false);

        return found;
    }

    /// <summary>
    /// Recorre todas las coincidencias visibles de cada selector, en orden de selector y de DOM, y se detiene
    /// cuando el predicado devuelve verdadero. Un selector que la pantalla no usa no aborta el barrido.
    /// </summary>
    private async Task<bool> TryEachVisibleMatchAsync(string[] selectors, Func<string, ILocator, Task<bool>> predicate)
    {
        IPage page = RequirePage();

        foreach (string selector in selectors)
        {
            try
            {
                ILocator all = page.Locator(selector);
                int count = await all.CountAsync().ConfigureAwait(false);

                for (int index = 0; index < Math.Min(count, MaxMatchesToScan); index++)
                {
                    ILocator candidate = all.Nth(index);

                    if (!await candidate.IsVisibleAsync().ConfigureAwait(false))
                    {
                        continue;
                    }

                    if (await predicate(selector, candidate).ConfigureAwait(false))
                    {
                        return true;
                    }
                }
            }
            catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
            {
                // Un selector que esta pantalla no usa, un campo que todavía no acepta escritura o un clic que
                // venció sobre un elemento que dejó de estar visible: se prueba el siguiente candidato.
            }
        }

        return false;
    }

    private async Task<bool> FillFirstVisibleAsync(string[] selectors, string value) =>
        await ActOnFirstVisibleAsync(selectors, locator => locator.FillAsync(
            value,
            new LocatorFillOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds })).ConfigureAwait(false);

    private async Task<bool> ClickFirstVisibleAsync(string[] selectors) =>
        await ActOnFirstVisibleAsync(selectors, locator => locator.ClickAsync(
            new LocatorClickOptions { Timeout = OutlookPlaywrightWait.ActionTimeoutMilliseconds })).ConfigureAwait(false);

    /// <summary>Busca el primer candidato visible y actúa sobre él; si ninguno aplica, no hace nada.</summary>
    private async Task<bool> ActOnFirstVisibleAsync(string[] selectors, Func<ILocator, Task> action) =>
        await TryEachVisibleMatchAsync(
            selectors,
            async (_, locator) =>
            {
                await action(locator).ConfigureAwait(false);

                return true;
            }).ConfigureAwait(false);
}
