using FonPrebel.Domain.Enums;

namespace FonPrebel.Application.Interfaces;

/// <summary>§2.30 r6-r13 (spec 0.31): cómo terminó la tanda de envío de la fase 4.</summary>
public enum EmailSendRunOutcome
{
    /// <summary>Se envió o intentó lo que correspondía y la tanda terminó.</summary>
    Completed = 0,

    /// <summary>No hay correo activo configurado: la fase no arranca y queda en cero (§2.30 r13).</summary>
    NotConfigured = 1,

    /// <summary>Antes de empezar no quedó una sesión activa de Outlook: no se envió nada.</summary>
    SessionNotActive = 2,

    /// <summary>La sesión se venció a mitad de la tanda y no se recuperó tras dos intentos (§2.30 r11).</summary>
    StoppedBySession = 3,

    /// <summary>El analista canceló la corrida entre un correo y el siguiente (§2.30 r12).</summary>
    Cancelled = 4,

    /// <summary>No se pudo armar o leer lo necesario para la tanda.</summary>
    Failed = 5,
}

/// <summary>Lote que se va a enviar y su identificador legible para la bitácora (§2.29 r2).</summary>
/// <param name="BatchId">Clave técnica del lote.</param>
/// <param name="BatchCode">Código legible del lote; nulo si no se conoce.</param>
/// <param name="PlanillaSheet">
/// Pestaña de la PLANILLA que se procesó (S79/T27); de su nombre salen el mes y el año del asunto y del cuerpo
/// del correo. Nula cuando no se conoce: se usa el mes del envío.
/// </param>
/// <param name="RetryFailed">
/// S86 (§2.28 r2): la tanda se hace sólo con los destinatarios <see cref="SendStatus.FALLIDO"/> que tienen PDF
/// generado y correo. Los <see cref="SendStatus.ENVIADO"/> no se reenvían y el resto no entra.
/// </param>
public sealed record EmailSendRequest(
    int BatchId,
    string? BatchCode = null,
    string? PlanillaSheet = null,
    bool RetryFailed = false);

/// <summary>
/// §2.30 r12: punto de control entre un correo y el siguiente. Devuelve verdadero cuando la corrida debe
/// detenerse; nunca se consulta a mitad del envío de un correo.
/// </summary>
/// <param name="processed">Correos ya enviados o fallidos.</param>
/// <param name="total">Correos disponibles del lote.</param>
public delegate Task<bool> EmailBatchCheckpoint(int processed, int total);

/// <summary>Resultado de la tanda de envío de la fase 4.</summary>
/// <param name="Outcome">Cómo terminó la tanda.</param>
/// <param name="Message">Texto para la pantalla y la bitácora, sin contraseñas ni contenido del correo.</param>
/// <param name="Sent">Correos confirmados como enviados en esta tanda.</param>
/// <param name="Failed">Correos que fallaron en esta tanda.</param>
/// <param name="Skipped">Jubilados sin correo registrado: no se envían ni cuentan como enviables.</param>
/// <param name="Available">Correos disponibles del lote (PDF generado y con correo).</param>
/// <param name="Pending">Correos que quedaron pendientes al terminar la tanda.</param>
public sealed record EmailSendRunResult(
    EmailSendRunOutcome Outcome,
    string Message,
    int Sent = 0,
    int Failed = 0,
    int Skipped = 0,
    int Available = 0,
    int Pending = 0)
{
    /// <summary>Correos enviados o fallidos en esta tanda.</summary>
    public int Processed => Sent + Failed;

    /// <summary>Indica si la tanda terminó de enviar lo que correspondía.</summary>
    public bool Succeeded => Outcome == EmailSendRunOutcome.Completed;
}

/// <summary>Cambio persistido del estado de envío de un destinatario (§2.30 r9 y r10).</summary>
/// <param name="BatchId">Lote del destinatario.</param>
/// <param name="Cedula">Cédula normalizada del destinatario.</param>
/// <param name="Status">Estado que quedó guardado en la base.</param>
/// <param name="ErrorMessage">Motivo del fallo o de la incertidumbre, si lo hay.</param>
public sealed record EmailRecipientStatusChange(
    int BatchId,
    string Cedula,
    SendStatus Status,
    string? ErrorMessage = null);

/// <summary>
/// §2.30 r7-r13 (spec 0.31, S67): tanda de envío de la fase 4. Mira la sesión de Outlook, recorre los
/// destinatarios del lote con PDF generado y correo, graba el estado de cada uno en el momento y deja en la
/// bitácora cada envío, cada fallo y la parada por sesión vencida.
/// </summary>
public interface IEmailSendingService
{
    /// <summary>Avisa en cada cambio de estado que ya quedó grabado en la base (§2.30 r9).</summary>
    event EventHandler<EmailRecipientStatusChange>? RecipientStatusChanged;

    /// <summary>
    /// Recorre los destinatarios pendientes del lote, uno por uno. Sin correo activo no arranca nada; sin sesión
    /// activa no envía nada; un fallo no frena la tanda y una sesión vencida se reintenta una vez. El punto de
    /// control de cancelación se consulta entre correo y correo, nunca a mitad de un envío.
    /// </summary>
    Task<EmailSendRunResult> SendBatchAsync(
        EmailSendRequest request,
        EmailBatchCheckpoint? checkpoint = null,
        CancellationToken cancellationToken = default);
}
