using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FonPrebel.Application.Services;

/// <summary>Periodo de la corrida: el mes (en mayúsculas) y el año que van en el asunto, el cuerpo y las carpetas.</summary>
/// <param name="MonthName">Nombre del mes en español y en mayúsculas, por ejemplo <c>NOVIEMBRE</c>.</param>
/// <param name="Year">Año del periodo.</param>
public sealed record EmailSendPeriod(string MonthName, int Year)
{
    /// <summary>Número del mes, de 1 a 12: es el que nombra la carpeta en dos dígitos.</summary>
    public int MonthNumber => EmailSendText.MonthNumber(MonthName);
}

/// <summary>
/// Textos de la fase 4 —envío de correos— (T13/T27, §2.30 y §3 Fase 4): la leyenda sin correo configurado, el
/// motivo con el que un envío a medias se marca incierto y el asunto y el cuerpo del correo.
/// </summary>
/// <remarks>
/// S79/T27: el asunto y el cuerpo son los que pidió el analista. El mes sale de la pestaña de la PLANILLA que
/// se procesa y el año de esa misma pestaña o, si no lo trae, del momento del envío. Todo el texto vive acá,
/// en este único lugar, para que el analista lo ajuste sin tocar el servicio ni la pantalla.
/// </remarks>
public static class EmailSendText
{
    /// <summary>§2.30 r13 y §2.28 r4: leyenda exacta cuando no hay correo activo configurado.</summary>
    public const string NotConfiguredLegend = "Para enviar correos, debe configurar un correo";

    /// <summary>
    /// §2.30 r9, T13: motivo con el que un envío que quedó <c>ENVIANDO</c> o <c>INCIERTO</c> de una corrida
    /// anterior pasa a <c>INCIERTO</c> y no se reenvía solo.
    /// </summary>
    public const string HalfwayReason = "quedó a medias en una corrida anterior";

    /// <summary>Código estable del error de un envío que quedó incierto por una corrida anterior.</summary>
    public const string HalfwayErrorCode = "CORRIDA_ANTERIOR";

    /// <summary>
    /// B3: motivo seguro y estable con el que queda FALLIDO un envío que el navegador no pudo completar. No lleva
    /// el texto de la excepción ni el contenido del correo: es lo que va a la pantalla, a la base y a la bitácora
    /// de errores (§2.29 r3).
    /// </summary>
    public const string SendFailureReason = "Outlook no pudo completar el envío del correo.";

    /// <summary>
    /// B3: motivo seguro y estable cuando la tanda entera se detiene por una falla que no es de un destinatario.
    /// Tampoco lleva el texto de la excepción.
    /// </summary>
    public const string UnexpectedFailureReason = "No se pudo continuar el envío de correos.";

    /// <summary>
    /// §2.30 r17 (spec 0.34, S81): motivo exacto y estable cuando Outlook no deja abrir o llenar el campo Cc;
    /// el destinatario queda FALLIDO y no sale sin la copia.
    /// </summary>
    public const string CcFailureReason = "No se pudo agregar la copia (CC) en Outlook.";

    /// <summary>S93/T41: motivo claro cuando el PDF no queda adjunto y confirmado en el compositor.</summary>
    public const string AttachmentFailureReason = "No se pudo adjuntar el PDF en Outlook.";

    /// <summary>S95/T43: motivo claro cuando el asunto no queda escrito y verificado en el compositor.</summary>
    public const string SubjectFailureReason = "No se pudo escribir el asunto en Outlook.";

    /// <summary>S95/T43: motivo claro cuando el cuerpo no queda escrito y verificado en el compositor.</summary>
    public const string BodyFailureReason = "No se pudo escribir el cuerpo del correo en Outlook.";

    /// <summary>S93/T41: motivo claro cuando Outlook no confirma el destinatario escrito en To/Para.</summary>
    public const string RecipientFailureReason = "No se pudo confirmar el destinatario en Outlook.";

    /// <summary>S93/T41: motivo claro cuando el botón «Enviar» está deshabilitado antes de pulsarlo.</summary>
    public const string SendDisabledReason = "Outlook no habilitó el botón «Enviar».";

    /// <summary>R4-001: tope de intentos cuando Outlook repite el modal «Please wait to send».</summary>
    public const string SendRetryLimitReason = "Outlook no confirmó el envío tras varios intentos.";

    /// <summary>
    /// §2.30 r28 (spec 0.53, S150): motivo exacto y estable cuando el «De» del mensaje ya compuesto no es la
    /// cuenta configurada; el destinatario queda FALLIDO sin enviarse. Nunca lleva direcciones ni asuntos.
    /// </summary>
    public const string FromMismatchReason =
        "La sesión de Outlook no corresponde: el remitente («De») del correo no es la cuenta configurada, así que no se envió.";

    /// <summary>
    /// Los meses en español y en mayúsculas, los mismos que nombran la carpeta del lote: la lista vive en
    /// <see cref="BatchFolderResolver"/> y no se repite acá (S143).
    /// </summary>
    private static IReadOnlyList<string> MonthNames => BatchFolderResolver.MonthFolders;

    /// <summary>
    /// S79/T27 y S83/T31: el mes sale de la pestaña de la PLANILLA que se procesa (por ejemplo «NOVIEMBRE» o
    /// «NOVIEMBRE 2026»); el año, de esa misma pestaña si lo trae y, si no, del momento de la corrida. Sin un mes
    /// reconocible en la pestaña, se usa el mes del momento de la corrida. Es la misma regla para el correo, los
    /// PDFs, los respaldos y los descartados (§2.28 r15).
    /// </summary>
    public static EmailSendPeriod PeriodFromSheet(string? planillaSheet, DateTime now)
    {
        string normalized = Normalize(planillaSheet);
        string? month = MonthNames.FirstOrDefault(name => Regex.IsMatch(normalized, $@"\b{name}\b"));
        Match yearMatch = Regex.Match(normalized, @"\b(20\d{2})\b");
        int year = yearMatch.Success
            ? int.Parse(yearMatch.Value, CultureInfo.InvariantCulture)
            : now.Year;

        return new EmailSendPeriod(month ?? MonthNames[Math.Clamp(now.Month, 1, 12) - 1], year);
    }

    /// <summary>Número del mes en español, de 1 a 12; 0 si el nombre no es uno de los doce meses.</summary>
    internal static int MonthNumber(string monthName) => BatchFolderResolver.MonthNumber(monthName);

    /// <summary>
    /// S79/T27: asunto del correo, con el mes, el año y el nombre completo del jubilado en mayúsculas, como lo
    /// pidió el analista: <c>Cuenta de cobro NOVIEMBRE AÑO 2026_NOMBRE COMPLETO</c>.
    /// </summary>
    public static string Subject(EmailSendPeriod period, string? fullName) =>
        $"Cuenta de cobro {period.MonthName} AÑO {period.Year}_{Name(fullName)}";

    /// <summary>
    /// S79/T27 y S93/T41: cuerpo del correo del analista con el mes y el año del periodo, separado en párrafos
    /// legibles: saludo, destinatario, cuerpo, contraseña, nota, agradecimiento, duda y despedida. Las mismas
    /// palabras del texto acordado, unidas con una línea en blanco entre párrafos.
    /// </summary>
    public static string Body(EmailSendPeriod period) => string.Join("\n\n", BodyParagraphs(period));

    /// <summary>Párrafos del cuerpo del correo, en el orden acordado con el analista (S79 y S93).</summary>
    public static IReadOnlyList<string> BodyParagraphs(EmailSendPeriod period) =>
    [
        "Cordial saludo",
        "Estimado Afiliad@",
        "Adjunto encontrará la cuenta de cobro correspondiente al mes de " +
        $"{period.MonthName} de {period.Year} con relación a los compromisos adquiridos con FONPREBEL.",
        "La contraseña del documento es su documento de Identidad sin puntos ni comas.",
        "Nota: Importante realizar la consignación a la cuenta corriente número 016-924-379-06, el soporte de pago " +
        "debe ser enviado al correo: lina.cardona@prebel.com.co",
        "Agradecemos abstenerse de efectuar el pago hasta recibir la correspondiente cuenta de cobro",
        "Cualquier duda e inquietud con gusto será atendida.",
        "Cordialmente;",
    ];

    /// <summary>Nombre del jubilado en mayúsculas y sin espacios sobrantes, para el final del asunto.</summary>
    private static string Name(string? fullName) => (fullName ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>Texto en mayúsculas y sin tildes, para buscar el nombre del mes dentro del nombre de la hoja.</summary>
    private static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string decomposed = text.Trim().Normalize(NormalizationForm.FormD);
        StringBuilder builder = new(decomposed.Length);

        foreach (char character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToUpperInvariant(character));
            }
        }

        return builder.ToString();
    }
}
