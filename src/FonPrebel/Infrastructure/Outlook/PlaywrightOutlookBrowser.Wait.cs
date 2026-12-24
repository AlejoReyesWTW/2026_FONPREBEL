using FonPrebel.Application.Interfaces;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// La espera de un estado reconocible de Outlook web (§2.30 r3-r4): sondeo de la ventana, «¿Mantener la
/// sesión iniciada?» (S74) y el tope del paso. Vive aparte de <c>PlaywrightOutlookBrowser.cs</c> para
/// respetar el límite de líneas de S2, como el resto de las parciales del navegador. S179 (spec 0.72):
/// también vive acá la lectura de la cuenta de la página —marcadores y barrido del contenido—, por el
/// mismo límite de S2.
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

    /// <summary>S178: recortes y marcas del camino tolerante del cierre de sesión de Microsoft.</summary>
    private const int MaxSignOutDetailLength = 200;

    /// <summary>S178: textos que delatan una navegación abortada o interrumpida por la propia página.</summary>
    private static readonly string[] AbortedNavigationMarkers =
    [
        "ERR_ABORTED",
        "navigation interrupted",
        "frame was detached",
        "ns_binding_aborted",
    ];

    /// <summary>
    /// S178 (spec 0.71): navega tolerando las navegaciones abortadas —la redirección del propio cierre de
    /// sesión de Microsoft puede abortar la navegación siguiente—: ante un error abortado se espera un
    /// instante y se reintenta una sola vez; cualquier otro fallo sube tal cual.
    /// </summary>
    private async Task NavigateToleratingAbortedNavigationAsync(
        IPage page,
        string url,
        CancellationToken cancellationToken)
    {
        try
        {
            await NavigateAsync(page, url, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsAbortedNavigation(exception))
        {
            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
            await NavigateAsync(page, url, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task NavigateAsync(IPage page, string url, CancellationToken cancellationToken)
    {
        await page
            .GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded })
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static bool IsAbortedNavigation(Exception exception)
    {
        string message = exception.Message ?? string.Empty;

        return AbortedNavigationMarkers.Any(marker =>
            message.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// S178 (spec 0.71): la página de cierre de Microsoft es una confirmación —título «Sign out»/«Cerrar
    /// sesión», botón visible y un envío a <c>logoutsession</c>—. Si hay un botón visible de cierre, se
    /// pulsa y se espera a que la página termine; si no lo hay —el envío es automático—, se sigue igual. El
    /// botón primario del flujo de Microsoft sólo se pulsa aquí: la aplicación ya está en esa página.
    /// </summary>
    private async Task ConfirmMicrosoftSignOutAsync(CancellationToken cancellationToken)
    {
        if (await AnyVisibleAsync(OutlookScreenMarkers.MicrosoftSignOutButtons).ConfigureAwait(false))
        {
            await ClickFirstVisibleAsync(OutlookScreenMarkers.MicrosoftSignOutButtons).ConfigureAwait(false);
            await WaitUntilLoadedAsync(RequirePage(), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// S178 (spec 0.71): cuando el cierre no se pudo hacer, la causa real queda en la bitácora de errores
    /// —tipo y mensaje saneados: sin correos, sin rutas del usuario y sin secretos— para que un fallo así
    /// no vuelva a perderse en silencio. El llamador sigue recibiendo nulo y conserva el «Se vio: …».
    /// </summary>
    private void LogSignOutFailure(Exception exception)
    {
        Serilog.ILogger logger = _logger ?? Serilog.Log.Logger;

        logger.Error(
            "Sesión de Outlook: el cierre de sesión de Microsoft no se pudo hacer. {Tipo:l}: {Detalle:l}",
            exception.GetType().Name,
            SanitizeSignOutDetail(exception.Message));
    }

    /// <summary>S178: el detalle del fallo queda sin correos, sin rutas del usuario y recortado.</summary>
    private static string SanitizeSignOutDetail(string? message)
    {
        string masked = OutlookSessionAccountRules.MaskEmails(message);

        // Rutas del usuario fuera: ningún segmento con barra invertida sobrevive en la bitácora.
        string safe = string.Join(
            " ",
            masked.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(token => !token.Contains('\\', StringComparison.Ordinal)));

        return safe.Length <= MaxSignOutDetailLength
            ? safe
            : safe[..(MaxSignOutDetailLength - 1)] + "…";
    }

    /// <summary>
    /// S179 (spec 0.72): guion del barrido del contenido de la página. Busca correos con forma válida en el
    /// título del documento, en el HTML completo del documento y en los textos visibles del cuerpo, y
    /// devuelve sólo las direcciones que halla: la página nunca entrega su contenido a la aplicación, sólo
    /// los correos que el barrido encuentra.
    /// </summary>
    private const string PageEmailSweepScript = """
        () => {
          const emails = [];
          const add = (text) => {
            if (typeof text !== 'string' || text.length === 0) return;
            const matches = text.match(/[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+/g) || [];
            for (const match of matches) emails.push(match);
          };
          try { add(document.title); } catch (e) { }
          try { add(document.documentElement ? document.documentElement.innerHTML : null); } catch (e) { }
          try { add(document.body ? document.body.innerText : null); } catch (e) { }
          return emails;
        }
        """;

    /// <summary>
    /// S179 (spec 0.72): el barrido del contenido de la página, mejor esfuerzo: una ventana que se cierra o
    /// navega mientras se lee deja el barrido sin resultados, sin romper el flujo. Sin lecturas, vacío.
    /// </summary>
    private async Task<List<string>> SweepPageEmailsAsync(CancellationToken cancellationToken)
    {
        try
        {
            string[] found = await RequirePage()
                .EvaluateAsync<string[]>(PageEmailSweepScript)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);

            return found
                .Where(value => OutlookSessionAccountRules.Knows(value))
                .Select(value => value.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception exception) when (IsBrowserGone(exception))
        {
            return [];
        }
    }

    /// <inheritdoc />
    /// <summary>
    /// S179 (spec 0.72): los marcadores del control de cuenta primero —con su diagnóstico enmascarado de
    /// siempre, vía <see cref="GetSignedInAccountAsync"/>— y después el barrido del contenido de la
    /// página, sin duplicar. Mejor esfuerzo: sin lecturas, la lista queda vacía y nunca se inventa cuenta.
    /// </summary>
    public async Task<IReadOnlyList<string>> ReadSessionAccountEmailsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        List<string> emails = [];

        string? marker = await GetSignedInAccountAsync(cancellationToken).ConfigureAwait(false);

        if (OutlookSessionAccountRules.Knows(marker))
        {
            emails.Add(marker.Trim());
        }

        foreach (string email in await SweepPageEmailsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (OutlookSessionAccountRules.Knows(email)
                && !emails.Contains(email, StringComparer.OrdinalIgnoreCase))
            {
                emails.Add(email.Trim());
            }
        }

        return emails;
    }

    /// <summary>
    /// S179 (spec 0.72): cierra la sesión desde el menú de la cuenta de Outlook —el control «mectrl» de
    /// Microsoft, con el DOM real que dio el analista—: abre el menú con su disparador (el toggle, el avatar
    /// #mectrl_headerPicture que va dentro de él o el botón de la cuenta), espera el botón de cierre y pulsa
    /// la opción «Sign in with a different account» («Iniciar sesión con otra cuenta», la vía directa al
    /// ingreso para otra cuenta) o, si no está, el botón de cierre («Sign out»/«Cerrar sesión",
    /// #mectrl_body_signOut) y espera a que la página termine. Devuelve verdadero cuando el menú apareció y
    /// se pulsó una opción; falso cuando el menú no apareció: el llamador usa el respaldo de la URL de
    /// cierre (S177/S178). Mejor esfuerzo: un disparador que no abre el menú deja pasar al siguiente.
    /// </summary>
    private async Task<bool> SignOutFromAccountMenuAsync(CancellationToken cancellationToken)
    {
        foreach (string trigger in OutlookAccountSelectors.AccountMenuTriggers)
        {
            if (!await AnyVisibleAsync([trigger]).ConfigureAwait(false))
            {
                continue;
            }

            await ClickFirstVisibleAsync([trigger]).ConfigureAwait(false);

            if (!await WaitForAnyVisibleAsync(OutlookAccountSelectors.AccountMenuSignOutButtons, cancellationToken)
                    .ConfigureAwait(false))
            {
                // El disparador no abrió el menú: se prueba el siguiente.
                continue;
            }

            await ClickAccountMenuOptionAsync(cancellationToken).ConfigureAwait(false);

            return true;
        }

        return false;
    }

    /// <summary>S179: dentro del menú, la opción de otra cuenta manda —es la vía directa al ingreso—; sin
    /// ella, el botón de cierre de la cuenta. Tras pulsar, la página queda en su redirección.</summary>
    private async Task ClickAccountMenuOptionAsync(CancellationToken cancellationToken)
    {
        string[] selectors = await AnyVisibleAsync(OutlookAccountSelectors.AccountMenuOtherAccountOptions)
                .ConfigureAwait(false)
            ? OutlookAccountSelectors.AccountMenuOtherAccountOptions
            : OutlookAccountSelectors.AccountMenuSignOutButtons;

        await ClickFirstVisibleAsync(selectors).ConfigureAwait(false);
        await WaitUntilLoadedAsync(RequirePage(), cancellationToken).ConfigureAwait(false);
    }
}
