using System.Text.RegularExpressions;
using FonPrebel.Application.Interfaces;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S180 (spec 0.73): capacidad opcional del navegador de decir si su ventana de Edge sigue viva mientras el
/// motor espera el ingreso manual. La implementa el navegador real con Playwright; los dobles de prueba la
/// implementan para simular la ventana que la persona cierra antes de entrar.
/// </summary>
public interface IOutlookManualSignInMonitor
{
    /// <summary>Verdadero mientras la ventana de Edge sigue viva; falso cuando se cerró o murió.</summary>
    Task<bool> IsWindowOpenAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// S180 (spec 0.73): capacidad opcional del navegador de leer la <b>identidad de la sesión</b> desde el
/// elemento dedicado del menú de la cuenta de Outlook —el control «mectrl» de Microsoft con el DOM real que
/// capturó el analista: <c>#mectrl_currentAccount_secondary</c> muestra el correo completo de la sesión—.
/// Abre el menú con su disparador, espera el elemento, lee su texto y cierra el menú con Escape. Mejor
/// esfuerzo: si el menú no aparece o el elemento no deja leer una dirección, devuelve nulo — nunca inventa
/// una cuenta. Es la fuente de identidad oficial: avala la aceptación de la sesión ya activa y la
/// validación inmediata después del «Sí» del analista.
/// </summary>
public interface IOutlookSessionAccountIdentityReader
{
    /// <summary>Correo de la sesión leído del elemento dedicado del menú de la cuenta; nulo si no se leyó.</summary>
    Task<string?> ReadSignedInAccountIdentityAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// S181 (spec 0.74): capacidad del navegador de decir el <b>nombre visible del buzón</b> —el del título de la
/// página («Email - Jhonatan Pedraza - Outlook»)— como verificación de respaldo cuando el correo no se puede
/// leer del menú de la cuenta ni de las cookies: un título con otro nombre es otra cuenta.
/// </summary>
public interface IOutlookSessionDisplayNameReader
{
    /// <summary>Nombre visible del buzón (la parte central del título de Outlook); nulo si no se leyó.</summary>
    Task<string?> ReadSessionDisplayNameAsync(CancellationToken cancellationToken = default);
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
    /// <summary>
    /// S180 (spec 0.73): la identidad oficial de la sesión se lee del menú de la cuenta. Abre el menú con su
    /// disparador —el toggle <c>#mectrl_main_toggle</c> o el botón/ancestro del avatar—, espera a que el
    /// elemento dedicado esté visible, lee su texto (la dirección completa; la elipsis es sólo CSS) y cierra
    /// el menú con Escape antes de devolver. Si el menú no aparece o el elemento no deja leer una dirección,
    /// devuelve nulo sin inventar nada. Mejor esfuerzo: una ventana que se cierra o navega mientras se lee
    /// deja la lectura sin resultado, sin romper el flujo.
    /// </summary>
    public async Task<string?> ReadSignedInAccountIdentityAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            IPage page = RequirePage();

            foreach (string trigger in OutlookAccountSelectors.AccountMenuTriggers)
            {
                if (!await AnyVisibleAsync([trigger]).ConfigureAwait(false))
                {
                    continue;
                }

                await ClickFirstVisibleAsync([trigger]).ConfigureAwait(false);

                if (!await WaitForAnyVisibleAsync(
                        OutlookAccountSelectors.AccountIdentityMarkers,
                        cancellationToken,
                        TimeSpan.FromMilliseconds(2500)).ConfigureAwait(false))
                {
                    // El disparador no abrió el menú: se cierra por si quedó a medio abrir y se prueba el siguiente.
                    await TryCloseAccountMenuAsync(page).ConfigureAwait(false);

                    continue;
                }

                string? identity = await ReadEmailFromMarkersAsync(
                        OutlookAccountSelectors.AccountIdentityMarkers,
                        cancellationToken)
                    .ConfigureAwait(false);

                await TryCloseAccountMenuAsync(page).ConfigureAwait(false);

                return identity;
            }

            // S180: el menú no dio la identidad (no abrió o no estaba el elemento): se busca la dirección
            // del buzón en las cookies de la sesión, que Playwright sí puede leer.
            return await ReadIdentityFromCookiesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsBrowserGone(exception))
        {
            return null;
        }
    }

    /// <summary>
    /// S180: respaldo de identidad cuando el menú de la cuenta no deja leer el correo — las cookies de la
    /// sesión de Outlook que Playwright sí puede leer (incluidas las HttpOnly) suelen traer la dirección del
    /// buzón. Devuelve sólo el correo cuando el conjunto es único; si hay varios o ninguno, nulo.
    /// </summary>
    private async Task<string?> ReadIdentityFromCookiesAsync(CancellationToken cancellationToken)
    {
        IBrowserContext? context = _context;

        if (context is null)
        {
            return null;
        }

        try
        {
            IReadOnlyList<BrowserContextCookiesResult> cookies = await context.CookiesAsync()
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            HashSet<string> emails = new(StringComparer.OrdinalIgnoreCase);

            foreach (BrowserContextCookiesResult cookie in cookies)
            {
                string value = Uri.UnescapeDataString(cookie.Value ?? string.Empty);

                foreach (Match match in Regex.Matches(
                             value,
                             @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+"))
                {
                    emails.Add(match.Value);
                }
            }

            return emails.Count == 1 ? emails.First() : null;
        }
        catch (Exception exception) when (IsBrowserGone(exception) || exception is TimeoutException)
        {
            return null;
        }
    }

    /// <summary>S181: lee el nombre visible del buzón desde el título de la página («Email - Jhonatan Pedraza - Outlook»).</summary>
    public async Task<string?> ReadSessionDisplayNameAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            IPage page = RequirePage();
            string? title = await page.TitleAsync().WaitAsync(cancellationToken).ConfigureAwait(false);

            // S181: el título cambia con el idioma («Email - X - Outlook» / «Correo: X - Outlook»);
            // el nombre se extrae de forma agnóstica del idioma y del prefijo.
            string? name = OutlookSessionAccountRules.DisplayNameFromTitle(title);

            if (name is null)
            {
                Serilog.ILogger logger = _logger ?? Serilog.Log.Logger;
                logger.Warning(
                    "Sesión de Outlook: el título de la página no deja leer el nombre del buzón (título «{Titulo:l}»). "
                    + "Si Outlook está en un idioma distinto de español o inglés, cámbialo a uno de esos dos para que "
                    + "la aplicación pueda comprobar la cuenta de la sesión.",
                    OutlookSessionAccountRules.MaskEmails(title));
            }

            return name;
        }
        catch (Exception exception) when (IsBrowserGone(exception))
        {
            return null;
        }
    }

    /// <summary>S180: cierra el menú de la cuenta con Escape, mejor esfuerzo —si la ventana se cerró o navegó
    /// mientras se leía, no hay nada que cerrar y el flujo sigue—.</summary>
    private async Task TryCloseAccountMenuAsync(IPage page)
    {
        try
        {
            await page.Keyboard.PressAsync("Escape").ConfigureAwait(false);
        }
        catch (Exception exception) when (OutlookPlaywrightWait.IsCandidateFailure(exception))
        {
        }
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

    /// <inheritdoc />
    /// <summary>
    /// S180 (spec 0.73): la ventana sigue viva mientras exista un contexto con una página que no esté
    /// cerrada —la persona pudo cerrar la ventana de Edge a mano o el proceso pudo morir—. Mejor esfuerzo:
    /// el estado se lee de la instancia de Playwright, sin tocar la página.
    /// </summary>
    public Task<bool> IsWindowOpenAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IBrowserContext? context = _context;
        IPage? page = _page;

        return Task.FromResult(context is not null && page is not null && !page.IsClosed);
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

        bool matches = OutlookSessionAccountRules.Matches(from, message.ExpectedFrom);

        if (!matches)
        {
            Serilog.ILogger logger = _logger ?? Serilog.Log.Logger;
            logger.Warning(
                "Envío de correo: el campo «De» del compositor no coincide con la cuenta configurada; leído = {Leido:l}, esperado = {Esperado:l}.",
                OutlookSessionAccountRules.MaskEmails(from),
                OutlookSessionAccountRules.MaskEmails(message.ExpectedFrom));
        }

        return matches;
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
