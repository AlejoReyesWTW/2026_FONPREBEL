using System.IO;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Reemplazo del original en un solo paso (A32): se trabaja sobre un archivo temporal en la misma carpeta
/// —mismo volumen, así el reemplazo es atómico— y solo al final se pisa el original.
/// </summary>
/// <remarks>
/// Un programa de sincronización puede tener el archivo tomado por un instante, así que el reemplazo se
/// reintenta unas pocas veces con una pausa corta antes de darse por vencido. Si <see cref="File.Replace(string, string, string?)"/>
/// no está disponible en el volumen, se usa <see cref="File.Move(string, string, bool)"/> con sobrescritura.
/// </remarks>
internal static class AtomicFileReplacement
{
    private const int Attempts = 3;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Nombre del archivo temporal, en la carpeta del original. Lleva un identificador propio para que dos
    /// escrituras nunca compartan temporal.
    /// </summary>
    internal static string TemporaryPathNextTo(string path)
    {
        string full = Path.GetFullPath(path);
        string folder = Path.GetDirectoryName(full) ?? ".";
        string name = $"{Path.GetFileNameWithoutExtension(full)}.escribiendo-{Guid.NewGuid():N}.xlsx";

        return Path.Combine(folder, name);
    }

    /// <summary>
    /// Reemplaza <paramref name="target"/> con <paramref name="temporary"/> en un solo paso, reintentando
    /// cuando el destino está tomado por un instante.
    /// </summary>
    internal static void Replace(string temporary, string target)
    {
        Exception? last = null;

        for (int attempt = 1; attempt <= Attempts; attempt++)
        {
            try
            {
                ReplaceOnce(temporary, target);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                last = exception;

                if (attempt < Attempts)
                {
                    Thread.Sleep(Pause);
                }
            }
        }

        throw new WorkbookWriteException(
            $"No se pudo reemplazar {Path.GetFileName(target)}: puede estar abierto en otro programa. " +
            "Hay que cerrarlo y volver a intentar. El archivo original quedó como estaba.",
            last!);
    }

    /// <summary>Descarta el temporal si quedó en disco. Nunca toca el original.</summary>
    internal static void TryDelete(string temporary)
    {
        try
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // El temporal sobrante no cambia el resultado: el original está intacto o ya reemplazado.
        }
    }

    /// <summary>
    /// Borra los temporales que dejó una corrida anterior sobre el mismo archivo.
    /// </summary>
    /// <remarks>
    /// La escritura descarta su temporal en el <c>finally</c>, así que por el camino normal no queda ninguno. El
    /// que sobrevive —el <c>… .escribiendo-&lt;guid&gt;.xlsx</c> que apareció junto al archivo del analista— es
    /// el de una corrida que murió con el proceso cerrado a mitad de la escritura: ningún <c>finally</c> corre
    /// cuando el proceso termina, y la limpieza no se puede hacer desde ahí. Lo que sí se puede es recogerlo en
    /// la escritura siguiente, antes de crear el temporal nuevo.
    /// </remarks>
    internal static void TrySweepStaleTemporaries(string path)
    {
        string full = Path.GetFullPath(path);
        string folder = Path.GetDirectoryName(full) ?? ".";
        string prefix = $"{Path.GetFileNameWithoutExtension(full)}.escribiendo-";

        try
        {
            foreach (string stale in Directory.GetFiles(folder, $"{prefix}*.xlsx"))
            {
                try
                {
                    File.Delete(stale);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Un temporal todavía tomado se queda; no impide la escritura que empieza.
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Sin carpeta legible no hay nada que recoger: el resto del camino informa lo que de verdad falla.
        }
    }

    private static void ReplaceOnce(string temporary, string target)
    {
        try
        {
            File.Replace(temporary, target, destinationBackupFileName: null, ignoreMetadataErrors: true);
        }
        catch (FileNotFoundException)
        {
            // No había original que reemplazar: el temporal pasa a ser el archivo definitivo en un solo paso.
            File.Move(temporary, target);
        }
        catch (Exception exception) when (exception is PlatformNotSupportedException or NotSupportedException)
        {
            File.Move(temporary, target, overwrite: true);
        }
    }
}
