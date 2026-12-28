using System.Text.RegularExpressions;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// §2.30 r1-r4: lo que la ventana de Edge muestra al abrir Outlook web. El motor de sesión (T12) y el envío
/// (T13) miran este estado en vez de conocer selectores: los selectores viven en la implementación con
/// Playwright (<c>Infrastructure/Outlook</c>) y las pruebas usan un doble de esta interfaz.
/// </summary>
public enum OutlookBrowserGate
{
    /// <summary>La sesión ya está iniciada: se ve el buzón y no aparece la pantalla de ingreso.</summary>
    SessionActive = 0,

    /// <summary>Aparece la pantalla de ingreso, con su campo de cuenta.</summary>
    LoginRequired = 1,

    /// <summary>Outlook pide la verificación en dos pasos (código, aplicación o llave).</summary>
    TwoFactorRequired = 2,

    /// <summary>Ni el buzón ni el ingreso: la página todavía no muestra algo reconocible.</summary>
    Unknown = 3,
}

/// <summary>§2.30 r7-r12: resultado tipado del envío de un correo por Outlook web.</summary>
public enum OutlookSendOutcome
{
    /// <summary>Outlook confirmó el envío y el compositor se cerró.</summary>
    Sent = 0,

    /// <summary>Outlook volvió a pedir el ingreso: la sesión se cayó a mitad de la tanda (§2.30 r11).</summary>
    SessionExpired = 1,

    /// <summary>El envío falló con un motivo conocido; la tanda sigue con el siguiente (§2.30 r8).</summary>
    Failed = 2,
}

/// <summary>
/// Resultado del envío de un correo. <see cref="FailureReason"/> es texto para la bitácora y la pantalla, sin
/// contraseñas ni contenido del correo (§2.29 r3).
/// </summary>
public sealed record OutlookSendResult(OutlookSendOutcome Outcome, string? FailureReason = null)
{
    /// <summary>El correo salió y Outlook lo confirmó.</summary>
    public static OutlookSendResult Sent { get; } = new(OutlookSendOutcome.Sent);

    /// <summary>Indica si el correo quedó confirmado como enviado.</summary>
    public bool Succeeded => Outcome == OutlookSendOutcome.Sent;

    /// <summary>Outlook volvió a la pantalla de ingreso.</summary>
    public static OutlookSendResult SessionExpired() =>
        new(OutlookSendOutcome.SessionExpired, "La sesión de Outlook caducó: Outlook volvió a pedir el ingreso.");

    /// <summary>El envío falló con su motivo, sin secretos.</summary>
    public static OutlookSendResult Failed(string reason) => new(OutlookSendOutcome.Failed, reason);
}

/// <summary>
/// §2.30 r7: un correo individual del jubilado —destinatario, asunto, cuerpo y el PDF adjunto de su
/// <c>BatchRecipient.PdfPath</c>—. El servicio de envío lo arma y el navegador lo escribe en Outlook web.
/// </summary>
public sealed record OutlookEmailMessage(string To, string Subject, string Body, string AttachmentPath)
{
    /// <summary>
    /// §2.30 r17 (spec 0.34): direcciones de la Copia (CC) visible, ya separadas y recortadas; vacía cuando no
    /// se configuró copia y el navegador no debe tocar el campo Cc.
    /// </summary>
    public IReadOnlyList<string> Cc { get; init; } = [];

    /// <summary>
    /// §2.30 r28 (spec 0.53, S150): la cuenta configurada que debe figurar como remitente («De») del mensaje
    /// compuesto. Antes de pulsar «Enviar» el navegador lee el «De» real y, si no coincide, no envía. Vacía
    /// cuando el llamador no la exige (por ejemplo una prueba del compositor).
    /// </summary>
    public string ExpectedFrom { get; init; } = string.Empty;
}

/// <summary>
/// §2.30 r27, r28 y r29 (spec 0.53, S150): cómo se compara la cuenta que reporta la sesión de Outlook con la
/// cuenta configurada. Vive sin navegador para poder probar los bordes en la suite.
/// </summary>
public static class OutlookSessionAccountRules
{
    private static readonly Regex EmailPattern = new(
        @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+",
        RegexOptions.Compiled);

    /// <summary>Dice si la sesión reportó una cuenta legible: una cuenta vacía es «desconocida».</summary>
    public static bool Knows(string? reported) => !string.IsNullOrWhiteSpace(reported);

    /// <summary>Verdadero cuando la cuenta reportada por la sesión es la configurada (sin mayúsculas ni espacios).</summary>
    public static bool Matches(string? reported, string? configured) =>
        Knows(reported)
        && Knows(configured)
        && string.Equals(reported!.Trim(), configured!.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// S181: nombre visible del buzón a partir del título de Outlook. Reconoce el formato inglés
    /// («Email - Jhonatan Pedraza - Outlook») y el español («Correo: Edwin Madrid - Outlook») y cualquier
    /// prefijo de la página («Bandeja de entrada - …»). Nulo si el título no trae nombre.
    /// </summary>
    public static string? DisplayNameFromTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        string text = title.Trim();
        int outlook = text.LastIndexOf("Outlook", StringComparison.OrdinalIgnoreCase);

        if (outlook > 0)
        {
            text = text[..outlook].TrimEnd(' ', '-', '–', '—', '|', ':');
        }

        if (text.Length == 0 || string.Equals(text, "Outlook", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string[] parts = text.Split(" - ", StringSplitOptions.RemoveEmptyEntries);
        string candidate = parts.Length > 0 ? parts[^1].Trim() : text;
        int colon = candidate.LastIndexOf(':');

        if (colon >= 0)
        {
            candidate = candidate[(colon + 1)..].Trim();
        }

        return candidate.Length == 0 ? null : candidate;
    }

    /// <summary>
    /// ¿El nombre visible del buzón (el del título de Outlook, «Email - Jhonatan Pedraza - Outlook») corresponde
    /// al correo configurado? Compara las palabras del nombre con las del usuario del correo (sin puntos ni
    /// mayúsculas), en cualquier orden. Es la verificación de respaldo cuando el correo no se puede leer del
    /// menú de la cuenta ni de las cookies: un título con otro nombre es otra cuenta.
    /// </summary>
    public static bool MatchesDisplayName(string? displayName, string? configured)
    {
        if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(configured))
        {
            return false;
        }

        string local = configured.Trim().Split('@')[0];
        string whole = NormalizeName(local);
        string shown = NormalizeName(displayName);

        if (whole.Length == 0 || shown.Length == 0)
        {
            return false;
        }

        if (string.Equals(whole, shown, StringComparison.Ordinal))
        {
            return true;
        }

        string[] localWords = local
            .Split(['.', '_', '-', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(NormalizeName)
            .Where(word => word.Length > 0)
            .OrderBy(word => word, StringComparer.Ordinal)
            .ToArray();
        string[] displayWords = displayName!
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(NormalizeName)
            .Where(word => word.Length > 0)
            .OrderBy(word => word, StringComparer.Ordinal)
            .ToArray();

        return localWords.Length > 0 && localWords.SequenceEqual(displayWords, StringComparer.Ordinal);
    }

    private static string NormalizeName(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string decomposed = text.Normalize(System.Text.NormalizationForm.FormD);
        System.Text.StringBuilder builder = new(decomposed.Length);

        foreach (char character in decomposed)
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToLowerInvariant(character));
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Verdadero sólo cuando la sesión reportó una cuenta legible y <b>no</b> es la configurada. Una cuenta
    /// desconocida no es «ajena»: no se inventa ni se descarta nada a ciegas (§2.30 r27).
    /// </summary>
    public static bool IsForeign(string? reported, string? configured) =>
        Knows(reported) && Knows(configured) && !Matches(reported, configured);

    /// <summary>Primera dirección de correo que aparece en un texto visible, o nula si no hay ninguna.</summary>
    public static string? EmailIn(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        Match match = EmailPattern.Match(text);

        return match.Success ? match.Value.Trim() : null;
    }

    /// <summary>
    /// S166 (spec 0.61): reemplaza cualquier dirección de correo de un texto por «usuario@dominio», para que el
    /// diagnóstico de la bandeja pueda describir lo que vio sin escribir jamás una dirección completa.
    /// </summary>
    public static string MaskEmails(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        return EmailPattern.Replace(text, "usuario@dominio").Trim();
    }
}

/// <summary>§2.30 r3, r4 y r6: en qué quedó el intento de completar cuenta y contraseña en Edge.</summary>
public enum OutlookSignInOutcome
{
    /// <summary>El ingreso quedó hecho y la sesión está activa en la ventana de Edge.</summary>
    SignedIn = 0,

    /// <summary>Outlook pidió la verificación en dos pasos; la completa el analista en Edge (§2.30 r4).</summary>
    TwoFactorRequired = 1,

    /// <summary>Outlook rechazó el ingreso o no dejó una sesión activa.</summary>
    Rejected = 2,
}

/// <summary>
/// §2.30 r1-r4 (spec 0.31): superficie mínima del navegador que hace la trampilla. La ventana es siempre
/// Microsoft Edge con un perfil propio y persistente; el código nunca ve el código de verificación en dos pasos.
/// </summary>
public interface IOutlookBrowser : IAsyncDisposable
{
    /// <summary>
    /// Abre Edge con el perfil de la aplicación y navega a Outlook web. Con <paramref name="headless"/> verdadero
    /// usa el modo en segundo plano (sin ventana visible ni foco); falso conserva la ventana visible actual.
    /// </summary>
    Task OpenAsync(CancellationToken cancellationToken = default, bool headless = false);

    /// <summary>Mira la ventana y dice si ya hay sesión, si hay que ingresar o si pide doble factor.</summary>
    Task<OutlookBrowserGate> InspectAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// §2.30 r27 y r29 (spec 0.53, S150): la cuenta con la que está iniciada la sesión de Outlook, leída del
    /// DOM real. Devuelve nulo cuando no se puede leer con certeza: nunca devuelve la cuenta configurada.
    /// </summary>
    Task<string?> GetSignedInAccountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// §2.30 r27 (spec 0.53, S150): descarta la sesión guardada en el perfil propio de la aplicación (cookies y
    /// almacenamiento del sitio) para volver a entrar con la cuenta configurada. No borra el perfil ni toca el
    /// Edge personal del usuario.
    /// </summary>
    Task DiscardSessionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Completa la cuenta y la contraseña guardadas en la pantalla de ingreso y envía el formulario. La
    /// contraseña nunca se registra ni se muestra fuera de la ventana de Edge (§2.10, §2.29 r3).
    /// </summary>
    Task<OutlookSignInOutcome> SignInAsync(
        string account,
        string password,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// §2.30 r4: espera a que el analista complete la verificación en dos pasos y la sesión quede activa.
    /// <b>No tiene tope de tiempo</b>: sólo termina cuando la sesión queda activa (verdadero), cuando Outlook
    /// vuelve a pedir el ingreso (falso) o cuando se cancela la tarea.
    /// </summary>
    Task<bool> WaitForSessionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// §2.30 r7, r8 y r11: arma el correo en Outlook web, adjunta el PDF del jubilado, lo envía y espera a que el
    /// compositor se cierre. Devuelve <see cref="OutlookSendOutcome.SessionExpired"/> cuando aparece el ingreso y
    /// <see cref="OutlookSendOutcome.Failed"/> con su motivo cuando el correo no sale.
    /// </summary>
    Task<OutlookSendResult> SendEmailAsync(
        OutlookEmailMessage message,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// §2.30 r29 (spec 0.53, S150): el motor de sesión dice con qué cuenta respondió la última sesión comprobada,
/// para que «Comprobar conexión» nombre la cuenta real y no la configurada. Nula cuando no se pudo leer.
/// </summary>
public interface IOutlookSessionAccountReporter
{
    /// <summary>Cuenta que reportó la sesión de Outlook en su última comprobación; nula si es desconocida.</summary>
    string? SignedInAccount { get; }
}

/// <summary>
/// §2.30 r2: el navegador se arma con el perfil propio de la aplicación, que conserva la sesión entre corridas
/// y entre reinicios. El servicio de sesión pide uno nuevo por cada comprobación y lo cierra al terminar.
/// </summary>
public interface IOutlookBrowserFactory
{
    /// <summary>Crea el navegador de una comprobación de sesión; todavía no está abierto.</summary>
    IOutlookBrowser Create();
}
