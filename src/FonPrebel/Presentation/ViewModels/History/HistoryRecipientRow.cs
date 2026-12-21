using CommunityToolkit.Mvvm.ComponentModel;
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
/// <remarks>
/// S139: la fila es observable y se actualiza en el sitio con <see cref="UpdateFrom"/>, de modo que el refresco
/// automático del Historial no crea personas nuevas. Cada celda avisa sólo cuando su valor cambió; lo que no
/// cambió no emite nada y la selección de texto y el foco sobreviven al refresco.
/// </remarks>
public sealed class HistoryRecipientRow : ObservableObject
{
    private string _fullName = string.Empty;
    private string _cedula = string.Empty;
    private string _email = string.Empty;
    private string _statusLabel = string.Empty;
    private string _statusColor = string.Empty;
    private string _durationText = SendTimingText.None;
    private string _reason = string.Empty;

    private HistoryRecipientRow()
    {
    }

    /// <summary>Nombre completo tal como quedó guardado; vacío cuando el lote no lo trae.</summary>
    public string FullName
    {
        get => _fullName;
        private set => SetField(ref _fullName, value, nameof(FullName), nameof(DisplayName));
    }

    /// <summary>Nombre visible: el completo o, si no hay, la cédula.</summary>
    public string DisplayName => FullName.Length > 0 ? FullName : Cedula;

    public string Cedula
    {
        get => _cedula;
        private set => SetField(ref _cedula, value, nameof(Cedula), nameof(DisplayName));
    }

    public string Email
    {
        get => _email;
        private set => SetField(ref _email, value, nameof(Email));
    }

    /// <summary>Estado legible del correo: Enviado, Fallido, Pendiente, Incierto, Omitido o Descartado.</summary>
    public string StatusLabel
    {
        get => _statusLabel;
        private set => SetField(ref _statusLabel, value, nameof(StatusLabel));
    }

    /// <summary>Color del estado, el mismo de la aplicación.</summary>
    public string StatusColor
    {
        get => _statusColor;
        private set => SetField(ref _statusColor, value, nameof(StatusColor));
    }

    /// <summary>
    /// Tiempo del último intento de envío (S106): cronómetro en vivo mientras está ENVIANDO, duración final
    /// cuando terminó en ENVIADO o FALLIDO y «—» cuando no hay tiempo que mostrar.
    /// </summary>
    public string DurationText
    {
        get => _durationText;
        private set => SetField(ref _durationText, value, nameof(DurationText));
    }

    /// <summary>Motivo del fallo o de la omisión; vacío cuando no hay nada que explicar.</summary>
    public string Reason
    {
        get => _reason;
        private set => SetField(ref _reason, value, nameof(Reason), nameof(HasReason));
    }

    /// <summary>Verdadero cuando hay un motivo que mostrar.</summary>
    public bool HasReason => Reason.Length > 0;

    /// <summary>Traduce la persona guardada en el lote a la fila visible del Historial.</summary>
    public static HistoryRecipientRow From(BatchHistoryRecipient recipient, DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(recipient);

        HistoryRecipientRow row = new();
        row.UpdateFrom(recipient, nowUtc);

        return row;
    }

    /// <summary>
    /// S139: actualiza esta misma fila con la persona que llegó del refresco. Sólo avisa de las celdas cuyo valor
    /// cambió, así el cronómetro vivo sigue corriendo y lo demás se queda quieto.
    /// </summary>
    public void UpdateFrom(BatchHistoryRecipient recipient, DateTime? nowUtc = null)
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

        FullName = row.FullName;
        Cedula = row.Cedula;
        Email = row.Email;
        StatusLabel = row.StatusLabel;
        StatusColor = row.StatusColor;
        DurationText = ComposeDuration(recipient, nowUtc ?? DateTime.UtcNow);
        Reason = row.Detail;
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

    /// <summary>Escribe la celda y avisa sólo si cambió, más las celdas que dependen de ella.</summary>
    private bool SetField(ref string field, string value, string propertyName, params string[] dependentNames)
    {
        if (!SetProperty(ref field, value, propertyName))
        {
            return false;
        }

        foreach (string dependent in dependentNames)
        {
            OnPropertyChanged(dependent);
        }

        return true;
    }
}
