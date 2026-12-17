using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.History;

namespace FonPrebel.Tests.History;

/// <summary>
/// S106 (T54): la columna «Tiempo» del detalle del Historial muestra la duración del último intento o el
/// cronómetro en vivo mientras el correo está en envío, y «—» cuando no hay tiempo que mostrar.
/// </summary>
public sealed class HistoryRecipientDurationTests
{
    private static readonly DateTime Now = new(2026, 11, 15, 12, 0, 10, DateTimeKind.Utc);

    [Fact]
    public void A_sent_recipient_shows_the_duration_in_seconds_or_minutes()
    {
        BatchHistoryRecipient shortOne = Recipient(SendStatus.ENVIADO, durationMs: 12_400);
        BatchHistoryRecipient longOne = Recipient(SendStatus.FALLIDO, durationMs: 65_000);

        Assert.Equal("12.4 s", HistoryRecipientRow.From(shortOne, Now).DurationText);
        Assert.Equal("1:05", HistoryRecipientRow.From(longOne, Now).DurationText);
    }

    [Fact]
    public void A_sending_recipient_shows_a_live_clock_measured_from_its_start()
    {
        DateTime started = Now.AddSeconds(-13.4);
        BatchHistoryRecipient sending = Recipient(SendStatus.ENVIANDO, startedUtc: started, durationMs: null);

        HistoryRecipientRow row = HistoryRecipientRow.From(sending, Now);

        Assert.Equal("Enviando", row.StatusLabel);
        Assert.Equal("13.4 s", row.DurationText);
    }

    [Fact]
    public void Without_a_start_or_duration_the_time_column_shows_a_dash()
    {
        Assert.Equal("—", HistoryRecipientRow.From(Recipient(SendStatus.PENDIENTE), Now).DurationText);
        Assert.Equal("—", HistoryRecipientRow.From(Recipient(SendStatus.ENVIANDO, startedUtc: null), Now).DurationText);
        Assert.Equal("—", HistoryRecipientRow.From(Recipient(SendStatus.ENVIADO, durationMs: null), Now).DurationText);
        Assert.Equal("—", HistoryRecipientRow.From(Recipient(SendStatus.FALLIDO, durationMs: null), Now).DurationText);
        Assert.Equal("—", HistoryRecipientRow.From(Recipient(SendStatus.INCIERTO, startedUtc: Now), Now).DurationText);
    }

    private static BatchHistoryRecipient Recipient(
        SendStatus status,
        DateTime? startedUtc = null,
        int? durationMs = null) =>
        new(
            "8123456",
            "Ana María",
            "ana@ejemplo.test",
            PdfStatus.GENERADO,
            status,
            LastErrorMessage: null,
            SendStartedAtUtc: startedUtc,
            SendDurationMs: durationMs);
}
