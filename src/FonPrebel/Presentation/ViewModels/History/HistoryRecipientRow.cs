using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Domain.Entities;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.ViewModels.History;

/// <summary>
/// Una persona en el detalle del Historial (§2.31, S85): nombre, cédula, correo, estado de su correo y su
/// motivo. El rótulo, el color y el motivo son los mismos de la pantalla Ejecución
/// (<see cref="EmailProgressRow"/>), para que un jubilado se lea igual en las dos secciones.
/// </summary>
public sealed class HistoryRecipientRow
{
    private HistoryRecipientRow()
    {
    }

    /// <summary>Nombre completo tal como quedó guardado; vacío cuando el lote no lo trae.</summary>
    public string FullName { get; private init; } = string.Empty;

    /// <summary>Nombre visible: el completo o, si no hay, la cédula.</summary>
    public string DisplayName => FullName.Length > 0 ? FullName : Cedula;

    public string Cedula { get; private init; } = string.Empty;

    public string Email { get; private init; } = string.Empty;

    /// <summary>Estado legible del correo: Enviado, Fallido, Pendiente, Incierto, Omitido o Descartado.</summary>
    public string StatusLabel { get; private init; } = string.Empty;

    /// <summary>Color del estado, el mismo de la aplicación.</summary>
    public string StatusColor { get; private init; } = string.Empty;

    /// <summary>
    /// Tiempo del último intento de envío (S106): cronómetro en vivo mientras está ENVIANDO, duración final
    /// cuando terminó en ENVIADO o FALLIDO y «—» cuando no hay tiempo que mostrar.
    /// </summary>
    public string DurationText { get; private init; } = SendTimingText.None;

    /// <summary>Motivo del fallo o de la omisión; vacío cuando no hay nada que explicar.</summary>
    public string Reason { get; private init; } = string.Empty;

    /// <summary>Verdadero cuando hay un motivo que mostrar.</summary>
    public bool HasReason => Reason.Length > 0;

    /// <summary>Traduce la persona guardada en el lote a la fila visible del Historial.</summary>
    public static HistoryRecipientRow From(BatchHistoryRecipient recipient, DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(recipient);

        // Las reglas de rótulo, color y motivo viven en un solo lugar: EmailProgressRow. Se le pasa el
        // destinatario con los campos que necesita y su traducción se reutiliza tal cual.
        EmailProgressRow row = EmailProgressRow.From(new BatchRecipient
        {
            Cedula = recipient.Cedula,
            FullName = recipient.FullName,
            Email = recipient.Email,
            PdfStatus = recipient.PdfStatus,
            SendStatus = recipient.SendStatus,
            LastErrorMessage = recipient.LastErrorMessage,
        });

        return new HistoryRecipientRow
        {
            FullName = row.FullName,
            Cedula = row.Cedula,
            Email = row.Email,
            StatusLabel = row.StatusLabel,
            StatusColor = row.StatusColor,
            DurationText = ComposeDuration(recipient, nowUtc ?? DateTime.UtcNow),
            Reason = row.Detail,
        };
    }

    private static string ComposeDuration(BatchHistoryRecipient recipient, DateTime nowUtc) =>
        recipient.SendStatus switch
        {
            SendStatus.ENVIANDO when recipient.SendStartedAtUtc is DateTime started =>
                SendTimingText.Running(started, nowUtc),
            SendStatus.ENVIADO or SendStatus.FALLIDO when recipient.SendDurationMs is int durationMs =>
                SendTimingText.Format(durationMs),
            _ => SendTimingText.None,
        };
}
