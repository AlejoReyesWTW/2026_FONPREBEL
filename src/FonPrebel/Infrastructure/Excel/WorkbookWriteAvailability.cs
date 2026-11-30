using System.IO;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// §3, fase 1, paso 4: ¿se puede abrir el Consolidado 2 para escribir ahora mismo? Es una sola pregunta y una
/// sola respuesta, sin leer el libro, sin copiarlo y sin reintentar: los reintentos son del reemplazo.
/// </summary>
/// <remarks>
/// Va junto a <see cref="AtomicFileReplacement"/> porque responde por el mismo archivo y en el mismo momento
/// del proceso: la comprobación corre antes de respaldar y de escribir, y el reemplazo es el último paso.
/// Abrir con <see cref="FileShare.None"/> y cerrar de inmediato alcanza para saber si otro programa lo tiene
/// tomado; si el archivo todavía no existe, nadie lo está tomando.
/// </remarks>
internal static class WorkbookWriteAvailability
{
    /// <summary>
    /// Verdadero cuando el libro se puede abrir para escribir en este instante: está cerrado, o todavía no
    /// existe. Falso cuando otro programa lo tiene tomado o no deja escribirlo.
    /// </summary>
    internal static bool CanOpenForWriting(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string full = path.Trim();

        if (!File.Exists(full))
        {
            return true;
        }

        try
        {
            using FileStream probe = new(full, FileMode.Open, FileAccess.Write, FileShare.None);

            return probe.CanWrite;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}
