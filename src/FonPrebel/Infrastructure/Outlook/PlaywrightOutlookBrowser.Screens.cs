using System.Text;
using FonPrebel.Application.Interfaces;
using Microsoft.Playwright;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>§2.30 r4 y r16 (spec 0.33, S74): qué hacer cuando aparece «¿Mantener la sesión iniciada?».</summary>
public enum KeepSignedInAction
{
    /// <summary>No es esa página o no se puede pulsar: no se toca nada y se sigue esperando.</summary>
    None = 0,

    /// <summary>Es la página de mantener la sesión y el botón «Sí» está visible: se pulsa.</summary>
    Accept = 1,
}

/// <summary>
/// §2.30 r4 y r16 (spec 0.33, T22/S74): los marcadores de la verificación real de Microsoft —la pantalla
/// «Compruebe su identidad» de <c>login.microsoftonline.com/common/resume</c> y su equivalente en inglés— y de
/// la página «¿Mantener la sesión iniciada?» / «Stay signed in?». La lógica vive aquí, sin navegador, para poder
/// probarla con la suite; los selectores los usan <see cref="PlaywrightOutlookBrowser"/>.
/// </summary>
public static class OutlookScreenMarkers
{
    // Textos de la verificación en dos pasos: los de la pantalla real del portátil del trabajo (S74), sus
    // equivalentes en inglés y los que ya reconocía la aplicación.
    public static readonly string[] TwoFactorPhrases =
    [
        "Compruebe su identidad",
        "Verify your identity",
        "Su organización requiere métodos de inicio de sesión adicionales",
        "Your organization requires additional sign-in methods",
        "Aprobar una solicitud en la aplicación",
        "Approve a request",
        "Usar un código de verificación",
        "Use a verification code",
        "Cara, huella digital, PIN o clave de seguridad",
        "Face, fingerprint, PIN or security key",
        "Escriba el código",
        "Enter code",
        "Apruebe la solicitud",
        "Approve sign in",
    ];

    // Identificadores estables del flujo de doble factor de Microsoft que ya existían.
    public static readonly string[] TwoFactorStableSelectors =
    [
        "#idTxtBx_SAOTCC_OTC",
        "#idDiv_SAOTCC_Description",
        "#idDiv_SAOTCAS_Description",
        "input[name=\"otc\"]",
        "input[autocomplete=\"one-time-code\"]",
    ];

    /// <summary>Todo lo que delata la pantalla de verificación en dos pasos, sin importar el idioma.</summary>
    public static readonly string[] TwoFactorMarkers =
        [.. TwoFactorStableSelectors, .. TextSelectors(TwoFactorPhrases)];

    /// <summary>Textos de la página «¿Mantener la sesión iniciada?» / «Stay signed in?».</summary>
    public static readonly string[] KeepSignedInPhrases =
    [
        "Mantener la sesión iniciada",
        "Stay signed in",
    ];

    /// <summary>Marcadores de la página de mantener la sesión: su casilla y los títulos en español e inglés.</summary>
    public static readonly string[] KeepSignedInMarkers =
        ["#KmsiCheckboxField", .. TextSelectors(KeepSignedInPhrases)];

    /// <summary>
    /// Botones de «Sí» / «Yes» de la página de mantener la sesión. <c>#idSIButton9</c> es el botón primario del
    /// flujo de Microsoft; el clic sólo se hace cuando la página de mantener la sesión está detectada.
    /// </summary>
    public static readonly string[] KeepSignedInButtons =
    [
        "#idSIButton9",
        "input[type=\"submit\"]#idSIButton9",
        "button:has-text(\"Sí\")",
        "button:has-text(\"Yes\")",
        "input[type=\"submit\"][value=\"Sí\"]",
        "input[type=\"submit\"][value=\"Yes\"]",
    ];


    
    /// <summary>
    /// Hosts de Outlook web autenticado (§2.30 r3 y r5, S78/T26): si la ventana de Edge está en uno de estos
    /// hosts y no muestra pantalla de ingreso, la sesión de Outlook está activa aunque el DOM de la bandeja no
    /// coincida con los marcadores. Fuera de estos hosts (o en un parecido) no cuenta.
    /// </summary>
    public static readonly string[] MailboxHosts =
    [
        "outlook.office.com",
        "outlook.office365.com",
        "outlook.cloud.microsoft",
        "outlook.live.com",
    ];

    /// <summary>Dice si la dirección pertenece a un host de Outlook web (él mismo o un subdominio suyo).</summary>
    public static bool IsMailboxHost(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return false;
        }

        string host = uri.Host.ToLowerInvariant();

        return MailboxHosts.Any(candidate => host == candidate
            || host.EndsWith("." + candidate, StringComparison.Ordinal));
    }

    /// <summary>Dice si un texto visible es la verificación en dos pasos, en español o en inglés.</summary>
    public static bool IsTwoFactorText(string? visibleText) => ContainsPhrase(visibleText, TwoFactorPhrases);

    /// <summary>Dice si un texto visible es la página de mantener la sesión iniciada.</summary>
    public static bool IsKeepSignedInText(string? visibleText) => ContainsPhrase(visibleText, KeepSignedInPhrases);

    /// <summary>
    /// §2.30 r4 y r16: sólo se pulsa «Sí» cuando la página de mantener la sesión está detectada y el botón está
    /// visible. La pantalla de ingreso y la de verificación nunca se pulsan por esta regla.
    /// </summary>
    public static KeepSignedInAction DecideKeepSignedIn(bool isKeepSignedInPage, bool offersYesButton) =>
        isKeepSignedInPage && offersYesButton ? KeepSignedInAction.Accept : KeepSignedInAction.None;

    /// <summary>
    /// §2.30 r4: clasifica la pantalla en el estado que entiende el motor de sesión. El doble factor manda
    /// sobre el ingreso y el buzón, y el buzón nunca se mira antes que el ingreso.
    /// </summary>
    public static OutlookBrowserGate ClassifyScreen(bool twoFactor, bool login, bool mailbox)
    {
        if (twoFactor)
        {
            return OutlookBrowserGate.TwoFactorRequired;
        }

        if (login)
        {
            return OutlookBrowserGate.LoginRequired;
        }

        return mailbox ? OutlookBrowserGate.SessionActive : OutlookBrowserGate.Unknown;
    }

    private static bool ContainsPhrase(string? visibleText, string[] phrases)
    {
        string text = OutlookAccountChooser.Normalize(visibleText);

        return text.Length > 0
            && phrases.Any(phrase => text.Contains(phrase, StringComparison.OrdinalIgnoreCase));
    }

    private static string[] TextSelectors(IEnumerable<string> phrases) =>
        [.. phrases.Select(phrase => $"text=/{EscapeForRegex(phrase)}/i")];

    // Escapa sólo lo que es especial en una expresión regular: los espacios quedan tal cual para que el
    // selector se lea como el texto visible de la pantalla.
    private static string EscapeForRegex(string phrase)
    {
        const string special = @"\.^$|?*+()[]{}";
        StringBuilder builder = new(phrase.Length * 2);

        foreach (char character in phrase)
        {
            if (special.Contains(character))
            {
                builder.Append('\\');
            }

            builder.Append(character);
        }

        return builder.ToString();
    }
}

public sealed partial class PlaywrightOutlookBrowser
{
    /// <inheritdoc />
    public OutlookScreenSnapshot? LastScreen { get; private set; }

    /// <summary>
    /// §2.30 r4: si la página es «¿Mantener la sesión iniciada?» o «Stay signed in?», pulsa «Sí» / «Yes» y
    /// devuelve verdadero para que la espera siga. En cualquier otra pantalla no toca nada.
    /// </summary>
    private async Task<bool> TryAcceptKeepSignedInAsync()
    {
        bool isKeepSignedInPage = await AnyVisibleAsync(OutlookScreenMarkers.KeepSignedInMarkers).ConfigureAwait(false);
        bool offersYesButton = isKeepSignedInPage
            && await AnyVisibleAsync(OutlookScreenMarkers.KeepSignedInButtons).ConfigureAwait(false);

        if (OutlookScreenMarkers.DecideKeepSignedIn(isKeepSignedInPage, offersYesButton) != KeepSignedInAction.Accept)
        {
            return false;
        }

        return await ClickFirstVisibleAsync(OutlookScreenMarkers.KeepSignedInButtons).ConfigureAwait(false);
    }

    /// <summary>§2.29 y S75: guarda la descripción corta de la pantalla recién inspeccionada para la bitácora.</summary>
    private async Task RecordLastScreenAsync(OutlookBrowserGate gate)
    {
        string? title = null;
        string? url = null;

        try
        {
            if (_page is not null)
            {
                title = await _page.TitleAsync().ConfigureAwait(false);
                url = _page.Url;
            }
        }
        catch (PlaywrightException)
        {
            // La ventana pudo cerrarse o navegar mientras se leía: se guarda el estado sin título ni dirección.
        }

        LastScreen = OutlookScreenSnapshot.Create(gate, title, url);
    }
}

/// <summary>
/// §2.30 r3 (spec 0.33, S76/T24): los fallos de un candidato de Playwright —incluido el vencimiento de un clic
/// o un relleno sobre un elemento que dejó de estar visible— se tratan como «este selector no aplica»: se prueba
/// el siguiente y la comprobación sigue. El <see cref="System.TimeoutException"/> de .NET no hereda de
/// <see cref="PlaywrightException"/> y antes escapaba hasta el servicio.
/// </summary>
public static class OutlookPlaywrightWait
{
    /// <summary>Tope de un clic o un relleno: un elemento oculto no retiene la comprobación 30 segundos.</summary>
    public const float ActionTimeoutMilliseconds = 5000;

    /// <summary>Verdadero para los fallos de candidato que no deben abortar la comprobación.</summary>
    public static bool IsCandidateFailure(Exception exception) =>
        exception is PlaywrightException or System.TimeoutException;
}
