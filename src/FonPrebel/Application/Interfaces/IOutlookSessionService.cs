namespace FonPrebel.Application.Interfaces;

/// <summary>§2.30 r3, r4, r6 y r13 (spec 0.31): cómo terminó la comprobación de la sesión de Outlook.</summary>
public enum OutlookSessionOutcome
{
    /// <summary>La sesión quedó activa: ya estaba iniciada o se logró con las credenciales guardadas (o el doble factor).</summary>
    Active = 0,

    /// <summary>No hay un correo activo configurado: la fase de envío queda inactiva (§2.9.3 r2, §2.30 r13).</summary>
    NotConfigured = 1,

    /// <summary>Hay correo activo pero no hay una contraseña utilizable en este perfil de Windows (§2.10).</summary>
    CredentialsUnavailable = 2,

    /// <summary>Después de dos intentos no quedó una sesión activa: la tanda de envío se detiene (§2.30 r6).</summary>
    Failed = 3,

    /// <summary>
    /// S102: la comprobación en segundo plano encontró verificación en dos pasos (o ingreso manual) y no abre
    /// ventana visible ni espera: la intervención humana ocurre sólo cuando el envío la necesita.
    /// </summary>
    VerificationRequired = 4,
}

/// <summary>
/// S102: cómo pide el llamador la sesión de Outlook. <see cref="Send"/> es el envío: primero headless y, si
/// hace falta ingreso o 2FA, reabre visible sólo para esa intervención humana. <see cref="Validation"/> es la
/// comprobación periódica o manual de Conexiones: sólo headless, nunca abre visible ni espera 2FA.
/// <see cref="Renew"/> es el reingreso pedido por el analista (S166, botón «Iniciar sesión de nuevo con la
/// cuenta configurada»): descarta la sesión guardada del perfil propio y vuelve a entrar con la cuenta
/// configurada, con la ventana visible si hace falta.
/// </summary>
public enum OutlookSessionMode
{
    /// <summary>Envío de correos: headless y con respaldo visible sólo para ingreso/2FA.</summary>
    Send = 0,

    /// <summary>Validación de conexión: headless sin intervención humana ni espera de 2FA.</summary>
    Validation = 1,

    /// <summary>S166: reingreso con la cuenta configurada; la sesión guardada se descarta antes de entrar.</summary>
    Renew = 2,
}

/// <summary>Resultado de <see cref="IOutlookSessionService.EnsureSessionAsync"/>.</summary>
/// <param name="Outcome">Cómo terminó la comprobación.</param>
/// <param name="FailedAttempts">Intentos de ingreso que contaron como fallidos (§2.30 r6).</param>
/// <param name="Message">Texto para la pantalla, sin contraseñas ni códigos (§2.29 r3).</param>
public sealed record OutlookSessionResult(OutlookSessionOutcome Outcome, int FailedAttempts, string Message)
{
    /// <summary>Indica si hay sesión activa para enviar correos.</summary>
    public bool SessionActive => Outcome == OutlookSessionOutcome.Active;
}

/// <summary>Estado observable del motor de sesión, para que la pantalla avise sin conocer el navegador.</summary>
public enum OutlookSessionPhase
{
    /// <summary>Todavía no se comprobó nada en esta corrida.</summary>
    Idle = 0,

    /// <summary>El motor está abriendo Edge y mirando la ventana.</summary>
    Checking = 1,

    /// <summary>El motor está completando cuenta y contraseña.</summary>
    SigningIn = 2,

    /// <summary>§2.30 r4: Outlook pide la verificación en dos pasos y el analista la completa en Edge.</summary>
    TwoFactorPending = 3,

    /// <summary>La sesión quedó activa.</summary>
    Active = 4,

    /// <summary>La sesión quedó caducada después de dos intentos fallidos.</summary>
    Expired = 5,

    /// <summary>No se pudo comprobar: falta correo, falta contraseña o hubo una falla del navegador.</summary>
    Unavailable = 6,
}

/// <summary>
/// §2.30 r4 (spec 0.31): instantánea del estado de la sesión. <see cref="Message"/> es el texto que la pantalla
/// muestra tal cual, por ejemplo el aviso del doble factor.
/// </summary>
/// <param name="Phase">Estado del motor.</param>
/// <param name="Message">Texto para el analista.</param>
/// <param name="ChangedAtUtc">Momento del cambio, en UTC.</param>
public sealed record OutlookSessionStatus(OutlookSessionPhase Phase, string Message, DateTime ChangedAtUtc)
{
    /// <summary>Estado inicial: no se comprobó nada todavía.</summary>
    public static OutlookSessionStatus Idle { get; } =
        new(OutlookSessionPhase.Idle, "Sin comprobar.", DateTime.MinValue);
}

/// <summary>
/// §2.30 r1-r6 (spec 0.31): motor de la sesión de Outlook por Edge. Abre Edge con el perfil propio, comprueba si
/// la sesión ya está activa, completa las credenciales guardadas, avisa y espera el doble factor, reintenta una
/// vez y deja el estado de la sesión anotado en la base local. Lo consumen la pantalla del envío (T14) y la
/// fase 4 (T13).
/// </summary>
public interface IOutlookSessionService
{
    /// <summary>Último estado conocido del motor; arranca en <see cref="OutlookSessionStatus.Idle"/>.</summary>
    OutlookSessionStatus Status { get; }

    /// <summary>Se dispara en cada cambio de <see cref="Status"/>, en el hilo que hace la comprobación.</summary>
    event EventHandler<OutlookSessionStatus>? StatusChanged;

    /// <summary>
    /// Deja la sesión de Outlook comprobada y activa, con dos intentos de ingreso como máximo (§2.30 r6). El
    /// modo decide si se permite abrir Edge visible para ingreso/2FA (envío) o si corre siempre en segundo plano
    /// (validación). Al cancelar cierra el navegador y propaga <see cref="OperationCanceledException"/>.
    /// </summary>
    Task<OutlookSessionResult> EnsureSessionAsync(
        CancellationToken cancellationToken = default,
        OutlookSessionMode mode = OutlookSessionMode.Send);
}

/// <summary>
/// S166 (spec 0.61): el reingreso con la cuenta configurada. El botón «Iniciar sesión de nuevo con la cuenta
/// configurada» de Conexiones descarta la sesión guardada en el perfil propio de la aplicación (las cookies y
/// el almacenamiento del sitio de Outlook; nunca el perfil completo ni el Edge personal del usuario) y vuelve
/// a entrar con la cuenta configurada —contraseña y verificación en dos pasos si hacen falta—; es la misma
/// vía de la comprobación de sesión, no un segundo mecanismo.
/// </summary>
public interface IOutlookSessionRenewal
{
    /// <summary>Descarta la sesión guardada y vuelve a entrar con la cuenta configurada.</summary>
    Task<OutlookSessionResult> RenewAsync(CancellationToken cancellationToken = default);
}
