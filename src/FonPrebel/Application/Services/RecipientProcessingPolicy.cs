using System.Net.Mail;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Application.Services;

/// <summary>
/// S8 (§2.8 reglas 6 y 12, Anexo F.9): reglas de no duplicación de artefactos, en un solo lugar y
/// consultables. No envía correos ni genera PDFs: sólo responde qué corresponde hacer con cada estado.
/// </summary>
/// <remarks>
/// <para>
/// Un correo confirmado como enviado no se reenvía en una reanudación normal (§2.8 regla 6). Un PDF ya
/// generado no se regenera (§2.16, Anexo F.6).
/// </para>
/// <para>
/// Un envío <see cref="SendStatus.INCIERTO"/> no se informa como enviado (§2.8 regla 12). S114 (§2.30 r24): el
/// reintento del play también lo toma, con la leyenda que avisa del riesgo de duplicado. En la reanudación normal
/// no se reenvía solo.
/// </para>
/// <para>
/// S115 (§2.30 r25): el correo del destinatario se valida con el mismo criterio de la tarjeta de correo
/// (<see cref="MailAddress"/> y coincidencia exacta de la dirección); vacío o mal formado queda omitido.
/// </para>
/// </remarks>
public sealed class RecipientProcessingPolicy
{
    /// <summary>Motivo guardado cuando el correo no tiene formato válido (S115).</summary>
    public const string InvalidEmailReason = "correo no válido";

    /// <summary>Detalle visible cuando el correo no tiene formato válido (S115).</summary>
    public const string InvalidEmailDetail = "El correo no es válido: no se envía.";

    /// <summary>
    /// S115: indica si el correo del destinatario se puede intentar enviar. Mismo criterio de la tarjeta de
    /// correo: <see cref="MailAddress"/> y coincidencia exacta de la dirección, recortando espacios primero.
    /// </summary>
    public static bool IsDeliverableEmail(string? email) =>
        !string.IsNullOrWhiteSpace(email) && IsValidEmail(email.Trim());

    /// <summary>S115: verdadero cuando hay un correo escrito pero su formato no es válido.</summary>
    public static bool IsInvalidEmail(string? email) =>
        !string.IsNullOrWhiteSpace(email) && !IsValidEmail(email.Trim());

    /// <summary>Estados de envío a los que todavía corresponde enviarles el correo (S114 incluye INCIERTO).</summary>
    public static IReadOnlyList<SendStatus> ResendableStatuses { get; } =
        new[] { SendStatus.PENDIENTE, SendStatus.FALLIDO, SendStatus.INCIERTO };

    private static bool IsValidEmail(string value)
    {
        try
        {
            MailAddress address = new(value);

            return string.Equals(address.Address, value, StringComparison.OrdinalIgnoreCase);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Estados del PDF a los que todavía corresponde generarles el archivo.</summary>
    public static IReadOnlyList<PdfStatus> RegenerableStatuses { get; } =
        new[] { PdfStatus.PENDIENTE, PdfStatus.FALLIDO };

    /// <summary>Indica si al jubilado todavía corresponde enviarle el correo.</summary>
    public bool CanResend(SendStatus status) => ResendableStatuses.Contains(status);

    /// <summary>Indica si al jubilado todavía corresponde generarle el PDF.</summary>
    public bool CanRegeneratePdf(PdfStatus status) => RegenerableStatuses.Contains(status);

    /// <summary>
    /// §2.28 reglas 4 y 9: un PDF <see cref="PdfStatus.DESCARTADO"/> no es un PDF válido del lote. Se movió a la
    /// carpeta de descartados porque el analista canceló la corrida, así que no se envía, no se regenera y no
    /// cuenta como documento disponible para el envío.
    /// </summary>
    public bool IsUsablePdf(PdfStatus status) => status != PdfStatus.DESCARTADO;

    /// <summary>
    /// Indica si el estado de envío ya tiene la confirmación del mecanismo de envío (§2.8 regla 12).
    /// </summary>
    public bool IsConfirmed(SendStatus status) => status == SendStatus.ENVIADO;

    /// <summary>
    /// Indica si se puede escribir <paramref name="target"/> sobre <paramref name="current"/>. Un envío
    /// confirmado nunca vuelve a <see cref="SendStatus.PENDIENTE"/>: eso lo dejaría otra vez "pendiente de
    /// enviar" y reenviable, contra §2.8 reglas 6 y 12. Sólo se retrocede desde estados no confirmados.
    /// </summary>
    public bool CanTransition(SendStatus current, SendStatus target) =>
        target != SendStatus.PENDIENTE || !IsConfirmed(current);

    /// <summary>
    /// Indica si el envío puede informarse como enviado. Sólo la confirmación del mecanismo de envío lo
    /// permite; un resultado incierto no es una confirmación.
    /// </summary>
    public bool IsReportedAsSent(SendStatus status) => status == SendStatus.ENVIADO;
}
