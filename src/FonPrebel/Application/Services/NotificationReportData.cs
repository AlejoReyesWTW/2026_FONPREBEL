using System.Globalization;
using FonPrebel.Application.Interfaces;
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
/// Estado de una fase del lote para el bloque de fases del informe (S128): el número, el estado que reporta la
/// base y, cuando la fase se omitió, el motivo que la dejó afuera.
/// </summary>
public sealed record NotificationReportPhaseSource(
    int Number,
    PhaseStatus Status,
    bool Omitted = false,
    string? Reason = null);

/// <summary>Fila del bloque de fases del informe: la fase, su nombre, su estado y el motivo de la omisión.</summary>
public sealed record NotificationReportPhaseRow(int Number, string Name, string Status, string Reason);

/// <summary>Datos del informe de notificaciones de un lote: las dos tablas de la fase 5, su identificación y sus fases.</summary>
public sealed record NotificationReport(
    string BatchCode,
    IReadOnlyList<NotificationReportNotifiedRow> Notified,
    IReadOnlyList<NotificationReportNotNotifiedRow> NotNotified)
{
    /// <summary>Período del lote en palabras, por ejemplo «agosto de 2026» (S128).</summary>
    public string PeriodLabel { get; init; } = string.Empty;

    /// <summary>Fecha y hora de generación del informe, legible (S128).</summary>
    public string GeneratedAt { get; init; } = string.Empty;

    /// <summary>Estado de las fases 1 a 5 del lote, con el motivo de las omitidas (S128).</summary>
    public IReadOnlyList<NotificationReportPhaseRow> Phases { get; init; } = [];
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

    /// <summary>Nombre de la hoja con el estado de las cinco fases del lote (S128).</summary>
    public const string PhasesSheet = "Fases";

    /// <summary>
    /// S132(6): título que explica qué contiene la hoja «Fases» —el estado de cada una y el motivo de las que se
    /// omitieron—, escrito como fila de título encima de su tabla.
    /// </summary>
    public const string PhasesSheetTitle = "Estado de cada fase del lote y motivo de las omitidas";

    /// <summary>Encabezados de la hoja «Notificados».</summary>
    public static IReadOnlyList<string> NotifiedHeaders { get; } =
        ["CÉDULA", "NOMBRE", "CORREO", "FECHA DE ENVÍO"];

    /// <summary>Encabezados de la hoja «No notificados».</summary>
    public static IReadOnlyList<string> NotNotifiedHeaders { get; } =
        ["CÉDULA", "NOMBRE", "CORREO", "ESTADO", "MOTIVO"];

    /// <summary>Encabezados del bloque de fases del informe.</summary>
    public static IReadOnlyList<string> PhaseHeaders { get; } =
        ["FASE", "NOMBRE", "ESTADO", "MOTIVO"];

    /// <summary>Estado de una fase que corrió y terminó bien.</summary>
    public const string PhaseCompletedStatus = "Completada";

    /// <summary>Estado de una fase que no se ejecutó porque faltó lo que necesita (§2.24.1).</summary>
    public const string PhaseOmittedStatus = "Omitida";

    /// <summary>Estado de una fase que todavía no corrió.</summary>
    public const string PhasePendingStatus = "Pendiente";

    /// <summary>Estado de una fase que terminó con un problema.</summary>
    public const string PhaseFailedStatus = "Fallida";

    /// <summary>Estado de una fase que se detuvo.</summary>
    public const string PhaseCancelledStatus = "Cancelada";

    /// <summary>Estado de una fase que está trabajando.</summary>
    public const string PhaseRunningStatus = "En curso";

    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-CO");

    /// <summary>Nombre de cada una de las cinco fases del proceso, en el orden del §3 del spec.</summary>
    private static readonly string[] PhaseNames = ["Lectura", "Completado", "PDFs", "Correos", "Informe"];

    /// <summary>Prefijo con el que la pantalla anuncia una fase omitida; no es parte del motivo.</summary>
    private const string OmittedDetailPrefix = "Omitida: ";

    /// <summary>
    /// Arma las dos tablas del informe a partir de los destinatarios persistidos y le pone la identificación del
    /// lote (S128): el período, la fecha y hora de generación y el estado de sus fases.
    /// </summary>
    public static NotificationReport Build(
        string batchCode,
        IReadOnlyList<BatchRecipient> recipients,
        int? periodYear = null,
        int? periodMonth = null,
        DateTime? generatedAt = null,
        IReadOnlyList<NotificationReportPhaseSource>? phases = null)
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
            Phases = BuildPhases(phases),
        };
    }

    /// <summary>
    /// Las cinco fases del informe: el estado de cada una sale de la base y, cuando la fase se omitió en la
    /// corrida, su motivo sale de la pantalla, que es lo último que la aplicación supo de ella (S128). Una fase
    /// fallida o cancelada que no trae motivo de pantalla lo toma del detalle que quedó en la base (S132).
    /// </summary>
    public static IReadOnlyList<NotificationReportPhaseSource> PhaseSources(
        IReadOnlyList<PhaseSnapshot>? persisted,
        IReadOnlyDictionary<int, string>? omittedReasons = null)
    {
        List<NotificationReportPhaseSource> sources = [];

        for (int number = 1; number <= PhaseNames.Length; number++)
        {
            PhaseSnapshot? row = persisted?.FirstOrDefault(item => item.Phase == number);
            PhaseStatus status = row?.Status ?? PhaseStatus.PENDIENTE;
            string? reason = null;
            bool omitted = omittedReasons is not null && omittedReasons.TryGetValue(number, out reason);

            if (!omitted)
            {
                reason = PersistedReason(row);
            }

            sources.Add(new NotificationReportPhaseSource(number, status, omitted, reason));
        }

        return sources;
    }

    /// <summary>
    /// S132: el motivo con el que la base cerró una fase que no terminó bien —el mensaje de su último error y, si
    /// no quedó, su código—. Una fase completada o que no corrió no tiene motivo: nadie lo registró.
    /// </summary>
    private static string? PersistedReason(PhaseSnapshot? phase)
    {
        if (phase is null || phase.Status is not (PhaseStatus.FALLIDA or PhaseStatus.CANCELADA))
        {
            return null;
        }

        string message = phase.LastErrorMessage?.Trim() ?? string.Empty;

        if (message.Length > 0)
        {
            return message;
        }

        string code = phase.LastErrorCode?.Trim() ?? string.Empty;

        return code.Length > 0 ? code : null;
    }

    /// <summary>
    /// Arma el bloque de fases del informe, de la 1 a la 5, con su nombre, su estado y el motivo de las omitidas.
    /// Sin fases no hay bloque: no se inventa un estado que nadie reportó.
    /// </summary>
    public static IReadOnlyList<NotificationReportPhaseRow> BuildPhases(
        IReadOnlyList<NotificationReportPhaseSource>? sources)
    {
        if (sources is null || sources.Count == 0)
        {
            return [];
        }

        List<NotificationReportPhaseRow> rows = [];

        for (int number = 1; number <= PhaseNames.Length; number++)
        {
            NotificationReportPhaseSource source = sources.FirstOrDefault(item => item.Number == number)
                ?? new NotificationReportPhaseSource(number, PhaseStatus.PENDIENTE);

            rows.Add(new NotificationReportPhaseRow(
                number,
                PhaseNames[number - 1],
                PhaseStatusLabel(source),
                PhaseReasonLabel(source)));
        }

        return rows;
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

    private static string PhaseStatusLabel(NotificationReportPhaseSource source)
    {
        if (source.Omitted)
        {
            return PhaseOmittedStatus;
        }

        return source.Status switch
        {
            PhaseStatus.COMPLETADA => PhaseCompletedStatus,
            PhaseStatus.FALLIDA => PhaseFailedStatus,
            PhaseStatus.CANCELADA => PhaseCancelledStatus,
            PhaseStatus.EN_EJECUCION or PhaseStatus.ESPERANDO_CONFIRMACION => PhaseRunningStatus,
            _ => PhasePendingStatus,
        };
    }

    private static string PhaseReasonLabel(NotificationReportPhaseSource source)
    {
        // S132: la fase que no llegó a completar —omitida, fallida o cancelada— dice su motivo y, cuando no dejó
        // ninguno, el guion del informe; una fase completada o pendiente no tiene motivo que mostrar.
        if (!source.Omitted && source.Status is not (PhaseStatus.FALLIDA or PhaseStatus.CANCELADA))
        {
            return string.Empty;
        }

        string reason = ReasonText(source.Reason);

        return reason.Length == 0 ? NoReason : reason;
    }

    /// <summary>El motivo sin el rótulo de la pantalla, con la frase en mayúscula inicial.</summary>
    private static string ReasonText(string? detail)
    {
        string text = detail?.Trim() ?? string.Empty;

        if (text.StartsWith(OmittedDetailPrefix, StringComparison.OrdinalIgnoreCase))
        {
            text = text[OmittedDetailPrefix.Length..].Trim();
        }

        return text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : string.Empty;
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
