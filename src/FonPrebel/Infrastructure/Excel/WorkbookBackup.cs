using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Copia de respaldo obligatoria del libro antes de escribirlo (A32).
///
/// Copia el archivo entero, byte a byte, a <c>Respaldo\{año}\{MM}</c> junto al original (§2.28 r15), y verifica la
/// copia contra el original: mismo tamaño y mismo sha256. Si algo no coincide, la escritura no empieza.
/// </summary>
/// <remarks>
/// <para>
/// El nombre lleva la fecha y la hora del respaldo —<c>{nombre} - {aaaa-MM-dd HH-mm-ss}.xlsx</c>— y nunca se
/// pisa un respaldo anterior: si el nombre ya existe se agrega un contador, <c>… (2).xlsx</c>.
/// </para>
/// <para>
/// El reloj se inyecta para que la prueba del nombre y del contador sea determinista; la aplicación usa el
/// reloj del equipo.
/// </para>
/// </remarks>
public sealed class WorkbookBackup : IWorkbookBackup
{
    /// <summary>Nombre de la carpeta de respaldo que se crea junto al archivo original.</summary>
    public const string FolderName = "Respaldo";

    private const string StampFormat = "yyyy-MM-dd HH-mm-ss";

    private readonly Func<DateTime> _clock;

    /// <summary>Respaldo con el reloj del equipo.</summary>
    public WorkbookBackup()
        : this(null)
    {
    }

    /// <summary>Respaldo con un reloj propio, para que la prueba del nombre sea determinista.</summary>
    public WorkbookBackup(Func<DateTime>? clock) => _clock = clock ?? (() => DateTime.Now);

    /// <summary>
    /// Ruta de la carpeta de respaldo que corresponde a un libro: <c>Respaldo\{año}\{MM}</c> junto a él, con el
    /// año y el mes del período de la PLANILLA (§2.28 r15).
    /// </summary>
    public static string FolderFor(string path, int periodYear, int periodMonth) =>
        System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)) ?? ".",
            FolderName,
            periodYear.ToString("0000", CultureInfo.InvariantCulture),
            periodMonth.ToString("00", CultureInfo.InvariantCulture));

    /// <inheritdoc />
    public WorkbookBackupResult Create(string path, int periodYear, int periodMonth)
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

        string fileName = System.IO.Path.GetFileName(path);
        string folder = FolderFor(path, periodYear, periodMonth);

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new WorkbookBackupException(
                $"No se pudo crear la carpeta de respaldo «{FolderName}» junto a {fileName}: " +
                $"{Reason(exception)}. No se escribió nada y el archivo original quedó como estaba.",
                exception);
        }

        string destination = NextFreeName(folder, path);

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
    /// Nombre libre dentro de la carpeta de respaldo: el de la marca de tiempo y, si ese ya existe, el mismo
    /// con un contador. Nunca devuelve un nombre ocupado.
    /// </summary>
    private string NextFreeName(string folder, string source)
    {
        string stem = System.IO.Path.GetFileNameWithoutExtension(source);
        string stamp = _clock().ToString(StampFormat, CultureInfo.InvariantCulture);
        string name = $"{stem} - {stamp}.xlsx";
        int counter = 2;

        while (File.Exists(System.IO.Path.Combine(folder, name)))
        {
            name = $"{stem} - {stamp} ({counter}).xlsx";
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
