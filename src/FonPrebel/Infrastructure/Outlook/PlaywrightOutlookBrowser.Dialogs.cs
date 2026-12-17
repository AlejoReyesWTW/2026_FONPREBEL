using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S110/T58: cierre de los diálogos modales del compositor («Discard message», «Please wait to send», avisos)
/// pulsando su botón de confirmación DENTRO del diálogo y verificando que el diálogo y su fondo modal
/// desaparecieron. Vive aparte para respetar el límite de líneas de S2.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    /// <summary>Dice si hay un diálogo modal del compositor visible (o su fondo modal tapando la página).</summary>
    private async Task<bool> AnyComposerDialogVisibleAsync() =>
        await AnyVisibleAsync(OutlookComposerSelectors.ComposerDialogMarkers).ConfigureAwait(false)
        || await AnyVisibleAsync(OutlookComposerSelectors.ComposerDialogBackdrops).ConfigureAwait(false);

    /// <summary>
    /// S110/T58: si hay un diálogo modal visible, pulsa su OK/Aceptar dentro del diálogo y verifica que el
    /// diálogo y su fondo desaparecieran; si sigue abierto pulsa Escape y vuelve a verificar. No pulsa nada
    /// cuando no hay diálogo visible y devuelve falso sólo si el diálogo sigue abierto.
    /// </summary>
    private async Task<bool> CloseComposerDialogsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (!await AnyComposerDialogVisibleAsync().ConfigureAwait(false))
            {
                return true;
            }

            bool clicked = await ClickFirstVisibleMatchAsync(OutlookComposerSelectors.DialogConfirmButtons)
                .ConfigureAwait(false);

            if (clicked && await WaitComposerDialogsClosedAsync(cancellationToken).ConfigureAwait(false))
            {
                return true;
            }

            await RequirePage().Keyboard.PressAsync("Escape").ConfigureAwait(false);

            return await WaitComposerDialogsClosedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return false;
        }
    }

    /// <summary>
    /// S110/T58: tras un clic de Enviar fallido, dice si un diálogo modal (o su fondo) tapa el botón; si es así
    /// lo cierra para que el llamador reintente el clic; si no hay diálogo ni overlay, no hace nada.
    /// </summary>
    private async Task<bool> TryClearSendOverlayAsync()
    {
        bool dialogVisible = await AnyComposerDialogVisibleAsync().ConfigureAwait(false);

        if (!dialogVisible && !await IsSendBlockedByOverlayAsync().ConfigureAwait(false))
        {
            return false;
        }

        if (!await CloseComposerDialogsAsync().ConfigureAwait(false))
        {
            return false;
        }

        return !await AnyComposerDialogVisibleAsync().ConfigureAwait(false);
    }

    /// <summary>Espera acotada a que el diálogo y su fondo modal dejen de estar visibles.</summary>
    private async Task<bool> WaitComposerDialogsClosedAsync(CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < 6; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!await AnyComposerDialogVisibleAsync().ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(_sendPollInterval, cancellationToken).ConfigureAwait(false);
        }

        return !await AnyComposerDialogVisibleAsync().ConfigureAwait(false);
    }
}
