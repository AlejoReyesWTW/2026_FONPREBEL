using System.IO;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Copia de seguridad del libro que se va a escribir, verificada byte a byte antes de tocar el original.
///
/// Es una obligación, no una comodidad: el archivo del analista son datos de dinero y no se escribe nada
/// sin un respaldo comprobado. La copia va entera, tal cual está el archivo, a una carpeta <c>Respaldo</c>
/// junto al original y, dentro, a las carpetas del año y el mes del período (§2.28 r15).
/// </summary>
public interface IWorkbookBackup
{
    /// <summary>
    /// Copia el libro a <c>Respaldo\{año}\{MM}</c> junto a su ubicación y verifica que la copia tenga el
    /// mismo tamaño y el mismo sha256 que el original.
    ///
    /// Nunca pisa un respaldo anterior. Lanza <see cref="WorkbookBackupException"/> si la carpeta no se
    /// puede crear, si la copia falla o si la verificación no coincide; en ese caso el original no se tocó.
    /// </summary>
    /// <param name="path">Libro que se va a respaldar.</param>
    /// <param name="periodYear">Año del período de la PLANILLA (§2.28 r15).</param>
    /// <param name="periodMonth">Mes del período, de 1 a 12 (§2.28 r15).</param>
    WorkbookBackupResult Create(string path, int periodYear, int periodMonth);
}

/// <summary>Respaldo creado y verificado: dónde quedó, cuánto ocupa y su huella.</summary>
public sealed record WorkbookBackupResult(string Path, long Bytes, string Sha256)
{
    /// <summary>Nombre del archivo de respaldo, que es lo que se le muestra al analista.</summary>
    public string FileName => System.IO.Path.GetFileName(Path);

    /// <summary>Resumen de una línea para la bitácora y la pantalla.</summary>
    public string Summary => $"Respaldo verificado: {FileName} ({Bytes} bytes).";
}

/// <summary>
/// Error al crear o verificar el respaldo. Cuando se lanza, la escritura no empezó y el original está
/// intacto.
/// </summary>
public sealed class WorkbookBackupException : WorkbookWriteException
{
    public WorkbookBackupException(string message) : base(message)
    {
    }

    public WorkbookBackupException(string message, Exception inner) : base(message, inner)
    {
    }
}
