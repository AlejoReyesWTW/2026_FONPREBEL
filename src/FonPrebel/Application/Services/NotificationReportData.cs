using System.Globalization;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Application.Services;

/// <summary>Fila de la hoja «Notificados» del informe de la fase 5.</summary>
public sealed record NotificationReportNotifiedRow(
    string Cedula,
    string FullName,
    string Email,
    string SentAt);

/// <summary>Fila de la hoja «No notificados» del informe de la fase 5.</summary>
public sealed record NotificationReportNotNotifiedRow(
    string Cedula,
    string FullName,
    string Email,
    string Estado,
    string Motivo);

/// <summary>
/// Datos del informe de notificaciones de un lote (T67, S119): las dos tablas de la fase 5 —notificados y no
/// notificados— y la identificación del lote. El informe tiene esas dos tablas y nada más (T79).
/// </summary>
public sealed record NotificationReport(
    string BatchCode,
    IReadOnlyList<NotificationReportNotifiedRow> Notified,
    IReadOnlyList<NotificationReportNotNotifiedRow> NotNotified)
{
    /// <summary>Período del lote en palabras, por ejemplo «agosto de 2026» (S128).</summary>
    public string PeriodLabel { get; init; } = string.Empty;

    /// <summary>Fecha y hora de generación del informe, legible (S128).</summary>
    public string GeneratedAt { get; init; } = string.Empty;

    /// <summary>Correo electrónico desde el que salieron los envíos del lote.</summary>
    public string SenderAccount { get; init; } = string.Empty;

    /// <summary>S182 (T130): lo que tardó el lote; nulo cuando no hay un fin guardado.</summary>
    public TimeSpan? Duration { get; init; }
}

/// <summary>
/// Construye las dos tablas del informe a partir de los destinatarios del lote (S119): los enviados con su
/// confirmación van a «Notificados» y fallidos, inciertos, pendientes y omitidos van a «No notificados» con su
/// estado y su motivo, con «—» cuando no hay motivo.
/// </summary>
public static class NotificationReportData
{
    /// <summary>Valor de la columna Motivo cuando no hay motivo.</summary>
    public const string NoReason = "—";

    /// <summary>Nombre de la hoja de notificados.</summary>
    public const string NotifiedSheet = "Notificados";

    /// <summary>Nombre de la hoja de no notificados.</summary>
    public const string NotNotifiedSheet = "No notificados";

    /// <summary>Encabezados de la hoja «Notificados».</summary>
    public static IReadOnlyList<string> NotifiedHeaders { get; } =
        ["CÉDULA", "NOMBRE", "CORREO", "FECHA DE ENVÍO"];

    /// <summary>Encabezados de la hoja «No notificados».</summary>
    public static IReadOnlyList<string> NotNotifiedHeaders { get; } =
        ["CÉDULA", "NOMBRE", "CORREO", "ESTADO", "MOTIVO"];

    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-CO");

    /// <summary>
    /// Arma las dos tablas del informe a partir de los destinatarios persistidos y le pone la identificación del
    /// lote (S128): el período y la fecha y hora de generación.
    /// </summary>
    public static NotificationReport Build(
        string batchCode,
        IReadOnlyList<BatchRecipient> recipients,
        int? periodYear = null,
        int? periodMonth = null,
        DateTime? generatedAt = null,
        string? senderAccount = null,
        TimeSpan? duration = null)
    {
        ArgumentNullException.ThrowIfNull(recipients);

        List<NotificationReportNotifiedRow> notified = [];
        List<NotificationReportNotNotifiedRow> notNotified = [];

        foreach (BatchRecipient recipient in recipients)
        {
            string cedula = recipient.Cedula?.Trim() ?? string.Empty;
            string fullName = recipient.FullName?.Trim() ?? string.Empty;
            string email = recipient.Email?.Trim() ?? string.Empty;

            if (recipient.SendStatus == SendStatus.ENVIADO && recipient.ConfirmedAtUtc is DateTime confirmed)
            {
                notified.Add(new NotificationReportNotifiedRow(
                    cedula,
                    fullName,
                    email,
                    confirmed.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Spanish)));

                continue;
            }

            (string estado, string motivo) = Classify(recipient, email);
            notNotified.Add(new NotificationReportNotNotifiedRow(cedula, fullName, email, estado, motivo));
        }

        return new NotificationReport(batchCode ?? string.Empty, notified, notNotified)
        {
            PeriodLabel = PeriodLabel(periodYear, periodMonth),
            GeneratedAt = (generatedAt ?? DateTime.Now).ToString("dd/MM/yyyy HH:mm", Spanish),
            SenderAccount = senderAccount?.Trim() ?? string.Empty,
            Duration = duration,
        };
    }

    /// <summary>El período del lote en palabras («agosto de 2026»); vacío si no se conoce el período.</summary>
    public static string PeriodLabel(int? year, int? month)
    {
        if (year is not int knownYear || month is not int knownMonth
            || knownYear <= 0 || knownMonth is < 1 or > 12)
        {
            return string.Empty;
        }

        return new DateTime(knownYear, knownMonth, 1).ToString("MMMM 'de' yyyy", Spanish);
    }

    /// <summary>
    /// Destinatario al que todavía corresponde un envío: tiene PDF generado y un correo con formato válido. Los
    /// omitidos por falta de PDF, sin correo o con correo inválido no cuentan como trabajo pendiente.
    /// </summary>
    public static bool IsSendable(BatchRecipient recipient)
    {
        ArgumentNullException.ThrowIfNull(recipient);

        return recipient.PdfStatus == PdfStatus.GENERADO
            && RecipientProcessingPolicy.IsDeliverableEmail(recipient.Email);
    }

    private static (string Estado, string Motivo) Classify(BatchRecipient recipient, string email)
    {
        if (recipient.SendStatus == SendStatus.ENVIADO)
        {
            return ("Enviado", "Sin confirmación de envío");
        }

        if (recipient.PdfStatus == PdfStatus.DESCARTADO)
        {
            return ("Omitido", "El PDF se descartó: no se envía.");
        }

        if (recipient.PdfStatus != PdfStatus.GENERADO)
        {
            return ("Omitido", "El PDF no está generado: no se envía.");
        }

        if (email.Length == 0)
        {
            return ("Omitido", "No tiene correo registrado: no se envía.");
        }

        if (RecipientProcessingPolicy.IsInvalidEmail(email))
        {
            return ("Omitido", RecipientProcessingPolicy.InvalidEmailDetail);
        }

        string motivo = string.IsNullOrWhiteSpace(recipient.LastErrorMessage)
            ? NoReason
            : recipient.LastErrorMessage.Trim();

        return recipient.SendStatus switch
        {
            SendStatus.FALLIDO => ("Fallido", motivo),
            SendStatus.INCIERTO => ("Incierto", motivo),
            SendStatus.PENDIENTE or SendStatus.ENVIANDO => ("Pendiente", motivo),
            _ => (recipient.SendStatus.ToString(), motivo),
        };
    }
}
