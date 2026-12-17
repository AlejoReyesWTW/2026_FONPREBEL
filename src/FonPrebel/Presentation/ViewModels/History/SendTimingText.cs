using System.Globalization;

namespace FonPrebel.Presentation.ViewModels.History;

/// <summary>
/// S106: formato estable del tiempo de envío del Historial. Menos de un minuto en segundos con un decimal
/// («12.4 s»); un minuto o más como minutos y segundos («1:05»); sin tiempo, una raya.
/// </summary>
internal static class SendTimingText
{
    /// <summary>Marca cuando no hay tiempo que mostrar.</summary>
    public const string None = "—";

    /// <summary>Formatea una duración en milisegundos.</summary>
    public static string Format(long durationMs)
    {
        long milliseconds = Math.Max(0, durationMs);

        if (milliseconds < 60_000)
        {
            double seconds = Math.Round(milliseconds / 1000.0, 1, MidpointRounding.AwayFromZero);

            return seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";
        }

        long totalSeconds = milliseconds / 1000;
        long minutes = totalSeconds / 60;
        long secondsPart = totalSeconds % 60;

        return string.Concat(
            minutes.ToString(CultureInfo.InvariantCulture),
            ":",
            secondsPart.ToString("00", CultureInfo.InvariantCulture));
    }

    /// <summary>Formatea el tiempo transcurrido desde el inicio de un envío que sigue en curso.</summary>
    public static string Running(DateTime startedUtc, DateTime nowUtc)
    {
        double elapsed = (nowUtc - startedUtc).TotalMilliseconds;

        return Format((long)Math.Round(Math.Max(0, elapsed), MidpointRounding.AwayFromZero));
    }
}
