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
}
