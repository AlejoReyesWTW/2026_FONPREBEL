using FonPrebel.Application.Interfaces;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// §2.30 r27, r28 y r29 (spec 0.53, S150): la cuenta con la que está iniciada la sesión de Outlook en el perfil
/// propio, el descarte de una sesión ajena y la comprobación del «De» del mensaje ya compuesto.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    /// <summary>Almacenamiento del sitio que se limpia al descartar una sesión; el perfil no se borra.</summary>
    private const string ClearSiteStorageScript =
        "() => { try { window.localStorage.clear(); window.sessionStorage.clear(); } catch (e) { } }";

    /// <inheritdoc />
    public async Task<string?> GetSignedInAccountAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return await ReadEmailFromMarkersAsync(OutlookAccountSelectors.SessionAccountMarkers, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DiscardSessionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // §2.30 r27: se limpia sólo la sesión guardada en el perfil propio de la aplicación —las cookies y el
        // almacenamiento del sitio—; el perfil no se borra y el Edge personal del usuario no se toca.
        IBrowserContext? context = _context;

        if (context is null)
        {
            try
            {
                context = RequirePage().Context;
            }
            catch (Exception exception) when (IsBrowserGone(exception))
            {
                context = null;
            }
        }

        if (context is not null)
        {
            await context.ClearCookiesAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await RequirePage()
                .EvaluateAsync(ClearSiteStorageScript)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (IsBrowserGone(exception))
        {
            // La ventana pudo cerrarse mientras se descartaba la sesión: no hay nada más que limpiar.
        }
    }

    /// <summary>
    /// §2.30 r28 (S150): con el mensaje ya compuesto, ¿el «De» visible es la cuenta configurada? Si el mensaje no
    /// trae remitente esperado, o si el campo no se puede leer, no se inventa un «De»: el envío sigue apoyado en
    /// la cuenta de la sesión ya comprobada. Sólo un «De» legible distinto de la cuenta configurada lo detiene.
    /// </summary>
    private async Task<bool> FromMatchesExpectedAsync(OutlookEmailMessage message, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message.ExpectedFrom))
        {
            return true;
        }

        string? from = await ReadEmailFromMarkersAsync(OutlookAccountSelectors.ComposerFromMarkers, cancellationToken)
            .ConfigureAwait(false);

        if (from is null)
        {
            Serilog.ILogger logger = _logger ?? Serilog.Log.Logger;
            logger.Warning(
                "Envío de correo: no se pudo leer el campo «De» del compositor; se envía con la cuenta de la sesión ya comprobada.");

            return true;
        }

        return OutlookSessionAccountRules.Matches(from, message.ExpectedFrom);
    }

    /// <summary>
    /// Lee la primera dirección de correo visible en los controles indicados —texto visible, <c>aria-label</c> o
    /// <c>title</c>—, en orden de candidato y de DOM. Devuelve nulo si ninguno deja leer una dirección: la cuenta
    /// queda desconocida y nunca se supone la configurada (§2.30 r27 y r29).
    /// </summary>
    private async Task<string?> ReadEmailFromMarkersAsync(string[] markers, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string? found = null;

        await TryEachVisibleMatchAsync(
            markers,
            async (_, candidate) =>
            {
                foreach (string? attribute in new string?[] { null, "aria-label", "title" })
                {
                    string? text = attribute is null
                        ? await candidate.TextContentAsync().ConfigureAwait(false)
                        : await candidate.GetAttributeAsync(attribute).ConfigureAwait(false);

                    string? email = OutlookSessionAccountRules.EmailIn(text);

                    if (email is not null)
                    {
                        found = email;

                        return true;
                    }
                }

                return false;
            }).ConfigureAwait(false);

        return found;
    }

    private static bool IsBrowserGone(Exception exception) =>
        OutlookPlaywrightWait.IsCandidateFailure(exception) || exception is InvalidOperationException;
}
