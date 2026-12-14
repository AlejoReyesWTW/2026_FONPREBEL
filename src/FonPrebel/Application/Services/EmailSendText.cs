namespace FonPrebel.Application.Services;

/// <summary>
/// Textos de la fase 4 —envío de correos— (T13, §2.30 y §3 Fase 4): la leyenda sin correo configurado, el
/// motivo con el que un envío a medias se marca incierto y el asunto y el cuerpo del correo.
/// </summary>
/// <remarks>
/// PROVISIONAL (T13): la spec no define el asunto ni el cuerpo del correo. Todo el texto del mensaje vive acá,
/// en este único lugar, para que el analista lo ajuste sin tocar el servicio ni la pantalla. El asunto y el
/// cuerpo son una copia breve de ejemplo: asunto «Cuenta de cobro» y un saludo que menciona el archivo adjunto.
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

    /// <summary>PROVISIONAL (T13): asunto del correo; el analista lo ajusta aquí.</summary>
    public const string ProvisionalSubject = "Cuenta de cobro";

    /// <summary>PROVISIONAL (T13): cuerpo breve del correo, que menciona el archivo PDF adjunto.</summary>
    public static string ProvisionalBody(string? fullName)
    {
        string greeting = string.IsNullOrWhiteSpace(fullName)
            ? "Buen día:"
            : $"Buen día, {fullName.Trim()}:";

        return $"{greeting}\n\n" +
               "Adjuntamos su cuenta de cobro en el archivo PDF adjunto.\n\n" +
               "Por favor revise el documento y comuníquese con nosotros si tiene alguna inquietud.\n\n" +
               "Fonprebel";
    }
}
