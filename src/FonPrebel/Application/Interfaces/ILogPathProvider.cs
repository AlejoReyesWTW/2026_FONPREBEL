namespace FonPrebel.Application.Interfaces;

/// <summary>
/// S159 (spec 0.57): el contrato del punto único que dice dónde vive la bitácora —la carpeta <c>Logs</c> hermana
/// de la carpeta de salida configurada—, la carpeta del día, la de los respaldos de lo vaciado y la de los días ya
/// escritos. Lo usan la escritura, la lectura, el respaldo y la ruta de sólo lectura de Configuración, para que
/// ninguna de esas piezas pueda apuntar a un lugar distinto.
/// </summary>
public interface ILogPathProvider
{
    /// <summary>La carpeta <c>Logs</c>, hermana de la carpeta de salida configurada, con la bitácora y sus copias.</summary>
    string LogsDirectory { get; }

    /// <summary>La carpeta del día: <c>Logs\AAAA\MES EN LETRAS\DÍA</c>.</summary>
    string DayDirectory(DateOnly day);

    /// <summary>Ruta de un archivo de la bitácora del día.</summary>
    string DayFile(DateOnly day, string fileName);

    /// <summary>S163: la carpeta de las copias de las bitácoras borradas: <c>Logs\Descartados\AAAA\MES EN LETRAS\DÍA</c>.</summary>
    string BackupDirectory(DateOnly day);

    /// <summary>La carpeta de un día ya escrito, en la raíz antigua: <c>%LOCALAPPDATA%\FonPrebel\Logs\AAAA-MM-DD</c>.</summary>
    string LegacyDayDirectory(DateOnly day);
}
