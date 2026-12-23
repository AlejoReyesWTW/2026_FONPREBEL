using System.IO;
using System.Security.Cryptography;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Copia de respaldo obligatoria del libro antes de escribirlo (A32; S143 y S158).
///
/// Copia el archivo entero, byte a byte, al destino que le indica quien llama —la ruta que resuelve
/// <see cref="BatchFolderResolver.BackupPath"/>: <c>&lt;raíz&gt;\Respaldo\AAAA\MES\DÍA\&lt;nombre original&gt; &lt;CÓDIGO&gt;.xlsx</c>— y
/// verifica la copia contra el original: mismo tamaño y mismo sha256. Si algo no coincide, la escritura no empieza.
/// </summary>
/// <remarks>
/// <para>
/// S158 y S164 (§2.12.2): el respaldo se llama como el archivo original, con el código del lote añadido al final
/// antes de la extensión, para que dos corridas del mismo día tengan cada una el suyo y «Cancelar y deshacer»
/// restaure el respaldo de <b>esa</b> ejecución; el nombre no lleva una hora propia. Si el archivo ya existe se
/// agrega un contador —después del código del lote y antes de la extensión, <c>&lt;nombre&gt; &lt;CÓDIGO&gt; (2).xlsx</c>— y
/// nunca se pisa un respaldo anterior.
/// </para>
/// <para>
/// Si lo que llega es una carpeta y no la ruta del archivo, el respaldo se llama <see cref="DefaultFileName"/>
/// dentro de ella, con la misma regla de no pisar.
/// </para>
/// </remarks>
public sealed class WorkbookBackup : IWorkbookBackup
{
    /// <summary>Nombre del respaldo cuando sólo se indica la carpeta, sin lote ni código (la herramienta de ensayo).</summary>
    public const string DefaultFileName = "Respaldos.xlsx";

    /// <inheritdoc />
    public WorkbookBackupResult Create(string path, string folder)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new WorkbookBackupException("No se indicó el archivo que se quiere respaldar: no se escribió nada.");
        }

        if (!File.Exists(path))
        {
            throw new WorkbookBackupException(
                $"El archivo {path} no existe: no hay nada que respaldar ni que escribir. No se escribió nada.");
        }

        if (string.IsNullOrWhiteSpace(folder))
        {
            throw new WorkbookBackupException(
                "No se indicó dónde va el respaldo de la PLANILLA: no se escribió nada.");
        }

        string fileName = System.IO.Path.GetFileName(path);
        string destination = DestinationOf(folder.Trim());

        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(destination)!);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new WorkbookBackupException(
                $"No se pudo crear la carpeta de respaldo de {fileName}: " +
                $"{Reason(exception)}. No se escribió nada y el archivo original quedó como estaba.",
                exception);
        }

        destination = NextFreeName(destination);

        try
        {
            File.Copy(path, destination, overwrite: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new WorkbookBackupException(
                $"No se pudo copiar {fileName} a la carpeta de respaldo: {Reason(exception)}. " +
                "No se escribió nada y el archivo original quedó como estaba.",
                exception);
        }

        long sourceBytes = new FileInfo(path).Length;
        long copyBytes = new FileInfo(destination).Length;

        if (sourceBytes != copyBytes)
        {
            Discard(destination);

            throw new WorkbookBackupException(
                $"La copia de respaldo de {fileName} no coincide con el original: la copia tiene {copyBytes} " +
                $"bytes y el original {sourceBytes}. No se escribió nada y el archivo original quedó como estaba.");
        }

        string sourceHash = Sha256(path);
        string copyHash = Sha256(destination);

        if (!string.Equals(sourceHash, copyHash, StringComparison.Ordinal))
        {
            Discard(destination);

            throw new WorkbookBackupException(
                $"La copia de respaldo de {fileName} no coincide con el original: el sha256 de la copia es " +
                $"{copyHash} y el del original {sourceHash}. No se escribió nada y el archivo original quedó como estaba.");
        }

        return new WorkbookBackupResult(destination, copyBytes, copyHash);
    }

    /// <summary>
    /// El destino del respaldo: la ruta exacta del archivo cuando llega con extensión <c>.xlsx</c> —la que resuelve
    /// <see cref="BatchFolderResolver.BackupPath"/>— o <see cref="DefaultFileName"/> dentro de la carpeta indicada.
    /// </summary>
    private static string DestinationOf(string folderOrFile) =>
        folderOrFile.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
            ? folderOrFile
            : System.IO.Path.Combine(folderOrFile, DefaultFileName);

    /// <summary>
    /// Nombre libre dentro de la carpeta del respaldo: el del lote y, si ese ya existe, el mismo con un contador.
    /// Nunca devuelve un nombre ocupado.
    /// </summary>
    private static string NextFreeName(string destination)
    {
        if (!File.Exists(destination))
        {
            return destination;
        }

        string folder = System.IO.Path.GetDirectoryName(destination)!;
        string stem = System.IO.Path.GetFileNameWithoutExtension(destination);
        string name = $"{stem} (2).xlsx";
        int counter = 3;

        while (File.Exists(System.IO.Path.Combine(folder, name)))
        {
            name = $"{stem} ({counter}).xlsx";
            counter++;
        }

        return System.IO.Path.Combine(folder, name);
    }

    private static string Sha256(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Descarta una copia que no pasó la verificación, para que no quede como respaldo válido.</summary>
    private static void Discard(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Si no se puede descartar, el motivo de la falla ya se informó; no se cambia el mensaje por esto.
        }
    }

    private static string Reason(Exception exception) => exception switch
    {
        UnauthorizedAccessException => "no hay permiso para escribir en esa carpeta",
        FileNotFoundException => "el archivo ya no está en esa ubicación",
        _ => "el archivo puede estar abierto en otro programa o la carpeta no admite escritura",
    };
}
