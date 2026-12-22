namespace FonPrebel.Application.Interfaces;

/// <summary>
/// S160 (spec 0.57, §2.29 regla 3): la bitácora tiene respaldo y funciona igual que el respaldo del Excel de
/// insumos. Antes de vaciar un log desde la pantalla —y al empezar cada corrida— se copia el archivo del día a
/// <c>&lt;raíz de salida&gt;\Logs\Respaldos\&lt;AAAA&gt;\&lt;MES EN LETRAS&gt;\&lt;DÍA&gt;\</c> con la hora en el
/// nombre; en esa carpeta se acumulan tantas copias como veces se borre o se ejecute en el día.
/// </summary>
/// <remarks>
/// La carpeta de respaldos la resuelve <see cref="ILogPathProvider"/>, el punto único de las rutas de la bitácora:
/// así la copia cae dentro del mismo <c>Logs</c> oculto donde vive la bitácora y no en un lugar distinto.
/// </remarks>
public interface ILogBackupService
{
    /// <summary>
    /// Copia una bitácora del día a la carpeta de respaldos con la hora en el nombre.
    /// </summary>
    /// <param name="sourcePath">Ruta del archivo del log que se va a respaldar.</param>
    /// <param name="day">Día de la carpeta de respaldos: <c>AAAA\MES EN LETRAS\DÍA</c>.</param>
    /// <param name="requestedAtLocal">Momento de la solicitud: su hora va en el nombre de la copia.</param>
    /// <returns>La copia creada, o nulo cuando no hay nada que copiar —el archivo no existe o está en cero—.</returns>
    /// <exception cref="LogBackupException">
    /// No se pudo crear la carpeta, no se pudo copiar o la copia no coincide con el original. Cuando se lanza, el
    /// original quedó intacto.
    /// </exception>
    LogBackupResult? Backup(string sourcePath, DateOnly day, DateTime requestedAtLocal);

    /// <summary>
    /// Copia las bitácoras del día que tengan contenido —ejecución, errores e incongruencias—. Es el respaldo que
    /// se hace al empezar una corrida, antes de que la corrida escriba su primera línea del día.
    /// </summary>
    /// <param name="day">Día de la carpeta de respaldos: <c>AAAA\MES EN LETRAS\DÍA</c>.</param>
    /// <param name="requestedAtLocal">Momento de la solicitud: su hora va en el nombre de las copias.</param>
    IReadOnlyList<LogBackupResult> BackupDay(DateOnly day, DateTime requestedAtLocal);
}

/// <summary>Una copia de respaldo de la bitácora: de dónde salió, dónde quedó y cuánto ocupa.</summary>
/// <param name="SourcePath">Ruta del log que se copió.</param>
/// <param name="BackupPath">Ruta exacta de la copia, con la hora en el nombre.</param>
/// <param name="Bytes">Tamaño de la copia, verificado contra el original.</param>
public sealed record LogBackupResult(string SourcePath, string BackupPath, long Bytes)
{
    /// <summary>Nombre del archivo de la copia, que es lo que ve el analista en la carpeta del día.</summary>
    public string FileName => System.IO.Path.GetFileName(BackupPath);
}

/// <summary>
/// Error al respaldar una bitácora. Cuando se lanza, la copia no existe —o se descartó por no coincidir— y el
/// archivo original quedó como estaba: por eso la aplicación no vacía el log.
/// </summary>
public sealed class LogBackupException : Exception
{
    public LogBackupException(string message)
        : base(message)
    {
    }

    public LogBackupException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
