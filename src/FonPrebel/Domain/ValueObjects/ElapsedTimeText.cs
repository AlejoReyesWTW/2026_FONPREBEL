using System.Globalization;

namespace FonPrebel.Domain.ValueObjects;

/// <summary>
/// S182 (T130): el formato único de la duración de una corrida y de un lote. Se lee como hh:mm:ss y, cuando no
/// hay un inicio y un fin coherentes, se muestra una raya en lugar de inventar un tiempo.
/// </summary>
public static class ElapsedTimeText
{
    /// <summary>Marca cuando no hay duración que mostrar.</summary>
    public const string None = "—";

    /// <summary>Duración entre dos horas UTC; nula si falta alguna o si el fin es anterior al inicio.</summary>
    public static TimeSpan? Between(DateTime? startedAtUtc, DateTime? finishedAtUtc)
    {
        if (startedAtUtc is not DateTime start || finishedAtUtc is not DateTime finish || finish < start)
        {
            return null;
        }

        return finish - start;
    }

    /// <summary>Formatea una duración como hh:mm:ss; sin duración devuelve «—».</summary>
    public static string Format(TimeSpan? duration) =>
        duration is TimeSpan value ? Format(value) : None;

    /// <summary>Formatea una duración como hh:mm:ss, con las horas a dos dígitos como mínimo.</summary>
    public static string Format(TimeSpan duration)
    {
        TimeSpan safe = duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
        long hours = (long)safe.TotalHours;

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{hours:00}:{safe.Minutes:00}:{safe.Seconds:00}");
    }
}
