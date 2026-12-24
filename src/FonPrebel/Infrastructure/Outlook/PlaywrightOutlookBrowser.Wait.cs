using FonPrebel.Application.Interfaces;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// La espera de un estado reconocible de Outlook web (§2.30 r3-r4): sondeo de la ventana, «¿Mantener la
/// sesión iniciada?» (S74) y el tope del paso. Vive aparte de <c>PlaywrightOutlookBrowser.cs</c> para
/// respetar el límite de líneas de S2, como el resto de las parciales del navegador.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    /// <summary>Espera a que la ventana muestre un estado reconocible o a que venza el plazo del paso.</summary>
    private async Task<OutlookBrowserGate> WaitForGateAsync(CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_gateStepTimeout);
        OutlookBrowserGate gate = OutlookBrowserGate.Unknown;
        bool sawLogin = false;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // §2.30 r4 (S74): la página «¿Mantener la sesión iniciada?» puede salir después de la contraseña o
            // de la verificación; se pulsa «Sí» y se sigue esperando el estado reconocible.
            if (await TryAcceptKeepSignedInAsync().ConfigureAwait(false))
            {
                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
                continue;
            }

            gate = await InspectAsync(cancellationToken).ConfigureAwait(false);

            if (gate is OutlookBrowserGate.SessionActive or OutlookBrowserGate.TwoFactorRequired)
            {
                return gate;
            }

            // El ingreso puede verse un instante antes de que Outlook muestre el error: se le da una vuelta más.
            sawLogin |= gate == OutlookBrowserGate.LoginRequired;

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        return sawLogin ? OutlookBrowserGate.LoginRequired : gate;
    }

    /// <summary>Espera a que uno de los campos esté visible en la ventana; falso si venció el plazo del paso.</summary>
    private async Task<bool> WaitForAnyVisibleAsync(string[] selectors, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_gateStepTimeout);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await AnyVisibleAsync(selectors).ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>
    /// S175 (spec 0.68): ventana de asentamiento del atajo del host de Outlook. La dirección tiene que
    /// seguir siendo de un host de Outlook durante toda la ventana para que el atajo dé la sesión por
    /// activa; mientras la página redirige, no.
    /// </summary>
    internal static readonly TimeSpan HostSettleTime = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// S175 (spec 0.68): ventana más larga después de un descarte, porque la redirección del servidor
    /// hacia la pantalla de ingreso puede tardar más que la ventana de siempre.
    /// </summary>
    internal static readonly TimeSpan DiscardHostSettleTime = TimeSpan.FromSeconds(5);

    /// <summary>S175: sondeo de la dirección durante el asentamiento.</summary>
    private static readonly TimeSpan SettlePollInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>S175: la página terminó de cargar cuando el documento llegó a «complete».</summary>
    private const string PageLoadedScript = "() => document.readyState === 'complete'";

    /// <summary>
    /// S177 (spec 0.70): espera a que la página del cierre de sesión de Microsoft termine de cargar, con
    /// mejor esfuerzo: el cierre pudo quedar lento y la navegación de vuelta a Outlook sigue igual.
    /// </summary>
    private async Task WaitUntilLoadedAsync(IPage page, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow.Add(_gateStepTimeout);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await IsPageLoadedAsync(page).ConfigureAwait(false))
            {
                return;
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>S175: la ventana de asentamiento vigente de esta instancia; el descarte la alarga.</summary>
    private TimeSpan _hostSettleTime = HostSettleTime;

    /// <summary>
    /// S175 (spec 0.68): el atajo del host de Outlook sólo cuenta con la página cargada y con la dirección
    /// estable durante toda la ventana de asentamiento. Si la dirección no es de un host de Outlook, si la
    /// página no terminó de cargar o si la dirección se mueve durante la ventana —la redirección al ingreso
    /// aterrizó—, el atajo no cuenta y la pantalla se sigue mirando con sus marcadores.
    /// </summary>
    private async Task<bool> IsMailboxHostSettledAsync(CancellationToken cancellationToken)
    {
        IPage page = RequirePage();
        string url = page.Url;

        if (!OutlookScreenMarkers.IsMailboxHost(url)
            || !await IsPageLoadedAsync(page).ConfigureAwait(false))
        {
            return false;
        }

        DateTime deadline = DateTime.UtcNow.Add(_hostSettleTime);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(SettlePollInterval, cancellationToken).ConfigureAwait(false);

            if (!string.Equals(page.Url, url, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (DateTime.UtcNow >= deadline)
            {
                break;
            }
        }

        return await IsPageLoadedAsync(page).ConfigureAwait(false);
    }

    /// <summary>S175: mejor esfuerzo —una ventana que se cierra mientras se lee deja el atajo sin contar.</summary>
    private static async Task<bool> IsPageLoadedAsync(IPage page)
    {
        try
        {
            return await page.EvaluateAsync<bool>(PageLoadedScript).ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return false;
        }
    }
}
