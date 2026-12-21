using System.ComponentModel;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.History;

namespace FonPrebel.Tests.History;

/// <summary>
/// S139 (T85): la fila de una persona del Historial se actualiza en el sitio con la misma instancia. Cada celda
/// avisa sólo cuando su valor cambió: lo que no cambió no emite nada (la selección de texto y el foco se
/// conservan) y el cronómetro vivo sigue corriendo mientras la persona está en envío.
/// </summary>
public sealed class HistoryRecipientRowTests
{
    private static readonly DateTime Now = new(2026, 11, 15, 12, 0, 10, DateTimeKind.Utc);

    [Fact]
    public void S139_UpdateFrom_keeps_the_same_instance_and_emits_nothing_when_no_cell_changed()
    {
        BatchHistoryRecipient sending = Recipient(SendStatus.ENVIANDO, startedUtc: Now.AddSeconds(-13.4));
        HistoryRecipientRow row = HistoryRecipientRow.From(sending, Now);

        List<string?> changed = new();
        ((INotifyPropertyChanged)row).PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        row.UpdateFrom(sending, Now);

        Assert.Empty(changed);
        Assert.Equal("Enviando", row.StatusLabel);
        Assert.Equal("13.4 s", row.DurationText);
        Assert.Equal("8123456", row.Cedula);
        Assert.Equal("Ana María", row.DisplayName);
        Assert.Equal("ana@ejemplo.test", row.Email);
    }

    [Fact]
    public void S139_UpdateFrom_keeps_the_live_clock_running_and_updates_the_changed_cells()
    {
        HistoryRecipientRow row = HistoryRecipientRow.From(
            Recipient(SendStatus.ENVIANDO, startedUtc: Now.AddSeconds(-13.4)),
            Now);

        List<string?> changed = new();
        ((INotifyPropertyChanged)row).PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        row.UpdateFrom(Recipient(SendStatus.ENVIANDO, startedUtc: Now.AddSeconds(-13.4)), Now.AddSeconds(2));

        Assert.Equal("15.4 s", row.DurationText);
        Assert.Equal(new[] { nameof(HistoryRecipientRow.DurationText) }, changed);

        changed.Clear();

        row.UpdateFrom(
            Recipient(
                SendStatus.FALLIDO,
                durationMs: 12_400,
                error: "No se pudo agregar la copia (CC) en Outlook."),
            Now);

        Assert.Equal("Fallido", row.StatusLabel);
        Assert.Equal("12.4 s", row.DurationText);
        Assert.True(row.HasReason);
        Assert.Equal("No se pudo agregar la copia (CC) en Outlook.", row.Reason);
        Assert.Contains(nameof(HistoryRecipientRow.StatusLabel), changed);
        Assert.Contains(nameof(HistoryRecipientRow.StatusColor), changed);
        Assert.Contains(nameof(HistoryRecipientRow.Reason), changed);
        Assert.Contains(nameof(HistoryRecipientRow.HasReason), changed);
        // El cronómetro vivo («15.4 s») se convierte en la duración final («12.4 s»): esa celda sí cambió.
        Assert.Contains(nameof(HistoryRecipientRow.DurationText), changed);
        Assert.DoesNotContain(nameof(HistoryRecipientRow.Cedula), changed);
        Assert.DoesNotContain(nameof(HistoryRecipientRow.FullName), changed);
    }

    [Fact]
    public void S139_UpdateFrom_refreshes_the_name_and_its_display_name()
    {
        HistoryRecipientRow row = HistoryRecipientRow.From(Recipient(SendStatus.PENDIENTE), Now);

        List<string?> changed = new();
        ((INotifyPropertyChanged)row).PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        row.UpdateFrom(
            new BatchHistoryRecipient("8123456", "Ana María Gómez", "ana@ejemplo.test", PdfStatus.GENERADO, SendStatus.PENDIENTE, null),
            Now);

        Assert.Equal("Ana María Gómez", row.FullName);
        Assert.Equal("Ana María Gómez", row.DisplayName);
        Assert.Contains(nameof(HistoryRecipientRow.FullName), changed);
        Assert.Contains(nameof(HistoryRecipientRow.DisplayName), changed);
        Assert.DoesNotContain(nameof(HistoryRecipientRow.StatusLabel), changed);
        Assert.DoesNotContain(nameof(HistoryRecipientRow.Email), changed);
    }

    private static BatchHistoryRecipient Recipient(
        SendStatus status,
        DateTime? startedUtc = null,
        int? durationMs = null,
        string? error = null) =>
        new(
            "8123456",
            "Ana María",
            "ana@ejemplo.test",
            PdfStatus.GENERADO,
            status,
            LastErrorMessage: error,
            SendStartedAtUtc: startedUtc,
            SendDurationMs: durationMs);
}
