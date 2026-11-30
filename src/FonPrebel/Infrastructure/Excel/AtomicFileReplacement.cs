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

    private static void ReplaceOnce(string temporary, string target)
    {
        try
        {
            File.Replace(temporary, target, destinationBackupFileName: null, ignoreMetadataErrors: true);
        }
        catch (Exception exception) when (exception is PlatformNotSupportedException or NotSupportedException)
        {
            File.Move(temporary, target, overwrite: true);
        }
    }
}
