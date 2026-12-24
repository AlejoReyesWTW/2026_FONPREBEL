using FonPrebel.Application.Interfaces;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S177 (spec 0.70): capacidad opcional del navegador de cerrar la sesión de Microsoft —no la del perfil de
/// Edge ni la de Outlook— desde el extremo de cierre de sesión de Microsoft 365. La implementa el navegador
/// real con Playwright; los dobles de prueba la implementan cuando la prueba quiere el camino del cierre.
/// </summary>
public interface IOutlookMicrosoftSignOut
{
    /// <summary>
    /// Cierra la sesión de Microsoft en la ventana abierta y vuelve a navegar a Outlook web. Devuelve el
    /// estado reconocible de la pantalla al volver —ingreso o «Selección de la cuenta»
    /// (<see cref="OutlookBrowserGate.LoginRequired"/>), doble factor, sesión activa— y nulo cuando el
    /// cierre no se pudo hacer (por ejemplo un fallo de red al llegar al extremo de cierre).
    /// </summary>
    Task<OutlookBrowserGate?> SignOutMicrosoftAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// S179 (spec 0.72): capacidad opcional del navegador de leer los correos con forma de cuenta que la página
/// de Outlook muestra —los marcadores del control de cuenta y un barrido del contenido de la página, mejor
/// esfuerzo—. La lectura no decide nada: devuelve el conjunto de correos hallados y la decisión la toma el
/// motor de sesión con la cuenta configurada. La lista queda vacía cuando no se leyó nada: nunca devuelve
/// una cuenta inventada.
/// </summary>
public interface IOutlookSessionPageAccountReader
{
    /// <summary>Correos con forma de cuenta que la página muestra, sin duplicar; vacío si no se leyó nada.</summary>
    Task<IReadOnlyList<string>> ReadSessionAccountEmailsAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// S166 (spec 0.61): la cuenta con la que está iniciada la sesión de Outlook, el descarte de una sesión y la
/// comprobación del «De» del mensaje ya compuesto. La lectura del DOM <b>ya no decide</b> nada: la regla es la
/// cuenta registrada por la aplicación al iniciar sesión; esta lectura quedó como diagnóstico de apoyo que
/// deja en la bitácora la forma enmascarada de los candidatos, para fijar los marcadores reales de la bandeja.
/// </summary>
public sealed partial class PlaywrightOutlookBrowser
{
    /// <summary>Almacenamiento del sitio que se limpia al descartar una sesión, como acompañe del borrado del perfil propio (S176).</summary>
    private const string ClearSiteStorageScript =
        "() => { try { window.localStorage.clear(); window.sessionStorage.clear(); } catch (e) { } }";

    /// <summary>S166: cuántas líneas de forma de candidatos se escriben como máximo en la bitácora.</summary>
    private const int MaxCandidateShapes = 12;

    /// <summary>
    /// S177 (spec 0.70): extremo de cierre de sesión de Microsoft 365. Sin <c>post_logout_redirect_uri</c>,
    /// para no depender de un registro de aplicación; tras el cierre la aplicación vuelve a navegar a Outlook.
    /// </summary>
    public const string MicrosoftLogoutUrl = "https://login.microsoftonline.com/common/oauth2/v2.0/logout";

    /// <summary>S166: longitud máxima de cada valor del diagnóstico antes de recortarlo.</summary>
    private const int MaxShapeValueLength = 48;

    /// <inheritdoc />
    public async Task<string?> GetSignedInAccountAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        List<string> shapes = [];
        string? account = await ReadEmailFromMarkersAsync(
                OutlookAccountSelectors.SessionAccountMarkers,
                cancellationToken,
                shapes)
            .ConfigureAwait(false);

        LogAccountDiagnostics(account, shapes);

        return account;
    }

    /// <inheritdoc />
    /// <para>
    /// S176 (spec 0.69): el descarte no termina en las cookies. El perfil de Edge está firmado con una
    /// cuenta Microsoft y esa sesión del navegador vuelve a autenticar Outlook por SSO —evidencia del
    /// 24/12/2026: tras limpiar cookies y almacenamiento, Edge reabría directo en el buzón de la otra
    /// cuenta—, así que el descarte cierra Edge y borra la carpeta del perfil propio de la aplicación
    /// completa, que se vuelve a crear con la pre-semilla (S169). Sólo se borra esa carpeta exacta
    /// (jamás el Edge personal del analista ni una ruta parecida); si el perfil no se puede borrar, el
    /// descarte falla con su motivo real y no se sigue como si la sesión hubiera quedado descartada.
    /// </para>
    /// </summary>
    public async Task DiscardSessionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // S175 (spec 0.68): después de un descarte la redirección del servidor hacia la pantalla de ingreso
        // puede tardar más que la ventana de siempre, así que la ventana de asentamiento del atajo del host
        // se alarga en este navegador: sin eso, una lectura a destiempo daba la sesión por activa mientras
        // la página todavía iba hacia el ingreso.
        _hostSettleTime = DiscardHostSettleTime;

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

        // S176 (spec 0.69): con la limpieza del sitio hecha, Edge se cierra —el perfil no se puede borrar
        // con la ventana abierta— y el perfil propio se borra y se vuelve a crear con la pre-semilla. Si
        // el borrado falla, la excepción sube: el descarte no se finge (§2.30 r51). Sin contexto abierto
        // no hay ventana propia que cerrar (el navegador de diagnóstico sigue sirviendo) y el perfil se
        // borra igual: la sesión vive en el disco, no en la ventana.
        if (_context is not null)
        {
            await ClosePreviousContextAsync().ConfigureAwait(false);
        }

        await EdgeProfileInitializer.ResetForDiscardAsync(_profileDirectory).ConfigureAwait(false);
    }

    /// <summary>
    /// S177 (spec 0.70): cierra la sesión de Microsoft —no la del perfil de Edge— para romper la firma
    /// silenciosa de la cuenta de Windows (SSO/WAM) que vuelve a abrir el buzón después del descarte del
    /// perfil. Navega al extremo de cierre de sesión de Microsoft 365 (<see cref="MicrosoftLogoutUrl"/>,
    /// sin <c>post_logout_redirect_uri</c>), espera a que termine, vuelve a navegar a Outlook web y espera el
    /// asentamiento de S175 antes de mirar la pantalla. Devuelve el estado reconocible de la pantalla, o
    /// nulo cuando el cierre no se pudo hacer (por ejemplo un fallo de red): el llamador lo dice, no lo
    /// esconde. Una llamada es un solo cierre; el reintento jamás lo decide este método.
    /// </summary>
    /// <remarks>
    /// S178 (spec 0.71): la página de cierre es una <b>confirmación con botón</b> —título «Sign out»/
    /// «Cerrar sesión», <c>fShowButtons</c> y un envío a <c>logoutsession</c>—: tras cargarla se pulsa su
    /// botón visible (en español o inglés, o el primario de esa página) y se espera a que termine; si no hay
    /// botón, se sigue igual. Las navegaciones abortadas por la propia redirección del cierre se toleran con
    /// un reintento único. Si el cierre no se pudo hacer, la causa real queda en la bitácora de errores
    /// (tipo y mensaje saneados) y el llamador conserva el «Se vio: …».
    /// S179 (spec 0.72): la vía <b>principal</b> ya no es la URL de cierre sino el <b>menú de la cuenta de
    /// Outlook</b> (control «mectrl» de Microsoft, con el DOM real que dio el analista): abrir el menú y
    /// pulsar «Sign in with a different account» o «Sign out» (parcial <c>Wait</c>); la URL de cierre queda
    /// como <b>respaldo</b> cuando el menú no aparece.
    /// </remarks>
    public async Task<OutlookBrowserGate?> SignOutMicrosoftAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            IPage page = RequirePage();

            // S179 (spec 0.72): vía principal — el menú de la cuenta de Outlook. Si el menú no aparece, el
            // respaldo es la vía de la URL de cierre con su botón de confirmación (S177/S178).
            if (await SignOutFromAccountMenuAsync(cancellationToken).ConfigureAwait(false))
            {
                await NavigateToleratingAbortedNavigationAsync(page, OutlookMailUrl, cancellationToken)
                    .ConfigureAwait(false);

                return await WaitForGateAsync(cancellationToken).ConfigureAwait(false);
            }

            await NavigateToleratingAbortedNavigationAsync(page, MicrosoftLogoutUrl, cancellationToken)
                .ConfigureAwait(false);
            await WaitUntilLoadedAsync(page, cancellationToken).ConfigureAwait(false);

            await ConfirmMicrosoftSignOutAsync(cancellationToken).ConfigureAwait(false);

            await NavigateToleratingAbortedNavigationAsync(page, OutlookMailUrl, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (IsBrowserGone(exception))
        {
            // S178: nunca se silencia la causa —el tipo y el mensaje saneados quedan en la bitácora de errores.
            LogSignOutFailure(exception);

            return null;
        }

        return await WaitForGateAsync(cancellationToken).ConfigureAwait(false);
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
    /// <c>title</c>—, en orden de candidato y de DOM. Devuelve nulo si ninguno deja leer una dirección. Con
    /// <paramref name="shapes"/> va dejando, por cada candidato visible, la forma de su control (etiqueta, id,
    /// data-automationid, aria-label y título) con los correos enmascarados: es lo que alimenta el diagnóstico.
    /// </summary>
    private async Task<string?> ReadEmailFromMarkersAsync(
        string[] markers,
        CancellationToken cancellationToken,
        List<string>? shapes = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string? found = null;

        await TryEachVisibleMatchAsync(
            markers,
            async (_, candidate) =>
            {
                if (shapes is not null)
                {
                    shapes.Add(await DescribeCandidateAsync(candidate).ConfigureAwait(false));
                }

                foreach (string? attribute in new string?[] { null, "aria-label", "title", "data-user" })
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

    /// <summary>S166: escribe en la bitácora si la cuenta del DOM se pudo leer y, si no, la forma de los candidatos.</summary>
    private void LogAccountDiagnostics(string? account, List<string> shapes)
    {
        Serilog.ILogger logger = _logger ?? Serilog.Log.Logger;

        if (account is not null)
        {
            logger.Information(
                "Sesión de Outlook: la cuenta de la sesión se pudo leer del DOM con los candidatos actuales " +
                "(el correo queda enmascarado como usuario@dominio).");

            return;
        }

        if (shapes.Count == 0)
        {
            return;
        }

        logger.Information(
            "Sesión de Outlook: la cuenta de la sesión no se pudo leer en el DOM; forma de los candidatos visibles: {Candidatos:l}.",
            string.Join("; ", shapes.Take(MaxCandidateShapes)));
    }

    /// <summary>
    /// S166: describe la forma de un control del DOM —etiqueta, id, data-automationid, aria-label y título— con
    /// cualquier correo enmascarado como «usuario@dominio» y los identificadores largos recortados.
    /// </summary>
    private static async Task<string> DescribeCandidateAsync(ILocator candidate)
    {
        string tag = await ReadTagAsync(candidate).ConfigureAwait(false);
        string[] parts =
        [
            Part("id", await ReadShapeAttributeAsync(candidate, "id").ConfigureAwait(false)),
            Part("data-automationid", await ReadShapeAttributeAsync(candidate, "data-automationid").ConfigureAwait(false)),
            Part("aria-label", await ReadShapeAttributeAsync(candidate, "aria-label").ConfigureAwait(false), quoted: true),
            Part("title", await ReadShapeAttributeAsync(candidate, "title").ConfigureAwait(false), quoted: true),
            Part("texto", await ReadShapeTextAsync(candidate).ConfigureAwait(false), quoted: true),
        ];

        string shape = (tag.Length > 0 ? tag : "control") + ", " + string.Join(", ", parts.Where(part => part.Length > 0));

        return shape.Length == 0 ? "control sin atributos legibles" : shape;
    }

    private static string Part(string name, string value, bool quoted = false)
    {
        if (value.Length == 0)
        {
            return string.Empty;
        }

        string masked = OutlookSessionAccountRules.MaskEmails(value);

        if (masked.Length > MaxShapeValueLength)
        {
            masked = masked[..(MaxShapeValueLength - 3)] + "…";
        }

        return quoted ? $"{name}=«{masked}»" : $"{name}={masked}";
    }

    private static async Task<string> ReadTagAsync(ILocator candidate)
    {
        try
        {
            string? tag = await candidate.EvaluateAsync<string>("el => String(el.tagName || '').toLowerCase()")
                .ConfigureAwait(false);

            return tag?.Trim() ?? string.Empty;
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return string.Empty;
        }
    }

    private static async Task<string> ReadShapeAttributeAsync(ILocator candidate, string attribute)
    {
        try
        {
            string? value = await candidate.GetAttributeAsync(attribute).ConfigureAwait(false);

            return value?.Trim() ?? string.Empty;
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return string.Empty;
        }
    }

    private static async Task<string> ReadShapeTextAsync(ILocator candidate)
    {
        try
        {
            string? text = await candidate.TextContentAsync().ConfigureAwait(false);

            return (text ?? string.Empty).Replace("\r", " ", StringComparison.Ordinal)
                .Replace("\n", " ", StringComparison.Ordinal)
                .Trim();
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
            return string.Empty;
        }
    }

    private static bool IsBrowserGone(Exception exception) =>
        OutlookPlaywrightWait.IsCandidateFailure(exception) || exception is InvalidOperationException;
}
