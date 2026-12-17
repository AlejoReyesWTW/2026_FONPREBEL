using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>Una fila de la lista de progreso del envío de correos (§2.30 r10).</summary>
public sealed class EmailProgressRow
{
    public string Cedula { get; init; } = string.Empty;

    public string FullName { get; init; } = string.Empty;

    public string DisplayName => FullName.Length > 0 ? FullName : Cedula;

    public string Email { get; init; } = string.Empty;

    public string StatusLabel { get; init; } = string.Empty;

    public string StatusColor { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;

    public bool HasDetail => Detail.Length > 0;

    /// <summary>Traduce el destinatario persistido a la fila visible, con su estado propio y su motivo.</summary>
    public static EmailProgressRow From(BatchRecipient recipient)
    {
        ArgumentNullException.ThrowIfNull(recipient);

        string cedula = recipient.Cedula;
        string fullName = recipient.FullName?.Trim() ?? string.Empty;
        string email = recipient.Email?.Trim() ?? string.Empty;

        if (recipient.PdfStatus == PdfStatus.DESCARTADO)
        {
            return Create(cedula, fullName, email, "Descartado", ExecutionLabels.CancelledColor, "El PDF se descartó: no se envía.");
        }

        if (recipient.PdfStatus != PdfStatus.GENERADO)
        {
            return Create(cedula, fullName, email, "Omitido: sin PDF", ExecutionLabels.CancelledColor, "El PDF no está generado: no se envía.");
        }

        if (email.Length == 0)
        {
            return Create(cedula, fullName, email, "Omitido: sin correo", ExecutionLabels.CancelledColor, "No tiene correo registrado: no se envía.");
        }

        if (!RecipientProcessingPolicy.IsDeliverableEmail(email))
        {
            return Create(
                cedula,
                fullName,
                email,
                "Omitido: correo no válido",
                ExecutionLabels.CancelledColor,
                RecipientProcessingPolicy.InvalidEmailDetail);
        }

        return recipient.SendStatus switch
        {
            SendStatus.PENDIENTE => Create(cedula, fullName, email, "Pendiente", ExecutionLabels.PendingColor, string.Empty),
            SendStatus.ENVIANDO => Create(cedula, fullName, email, "Enviando", ExecutionLabels.RunningColor, string.Empty),
            SendStatus.ENVIADO => Create(cedula, fullName, email, "Enviado", ExecutionLabels.CompletedColor, string.Empty),
            SendStatus.FALLIDO => Create(cedula, fullName, email, "Fallido", ExecutionLabels.FailedColor, recipient.LastErrorMessage?.Trim() ?? string.Empty),
            SendStatus.INCIERTO => Create(cedula, fullName, email, "Incierto", ExecutionLabels.WaitingColor, recipient.LastErrorMessage?.Trim() ?? string.Empty),
            _ => Create(cedula, fullName, email, recipient.SendStatus.ToString(), ExecutionLabels.PendingColor, string.Empty),
        };
    }

    private static EmailProgressRow Create(
        string cedula,
        string fullName,
        string email,
        string status,
        string color,
        string detail) =>
        new()
        {
            Cedula = cedula,
            FullName = fullName,
            Email = email,
            StatusLabel = status,
            StatusColor = color,
            Detail = detail,
        };
}
