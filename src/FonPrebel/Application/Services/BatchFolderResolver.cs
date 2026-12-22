using System.Globalization;
using System.IO;

namespace FonPrebel.Application.Services;

/// <summary>
/// S143 (§2.12.2, §2.28 r9 y r15): <b>el único lugar donde se calcula la carpeta de un lote</b> —la de los PDFs,
/// la del respaldo verificado, la del informe de notificaciones y la de los descartados—, para que ninguna de esas
/// piezas pueda divergir de las demás.
/// </summary>
/// <remarks>
/// <para>
/// La carpeta es <c>&lt;raíz&gt;\&lt;AAAA&gt;\&lt;MES&gt;\&lt;DÍA&gt;\&lt;CÓDIGO DEL LOTE&gt;</c>, con el año, el
/// mes y el día de la <b>fecha de creación del lote</b> —la del inicio de su ejecución—, el mes con su nombre en
/// español y en mayúsculas (ENERO…DICIEMBRE) y el día sin ceros (7, 22). Todo lo que produce el lote se escribe
/// siempre en esa carpeta, aunque la corrida cruce la medianoche.
/// </para>
/// <para>
/// Los <b>descartados</b> usan la misma estructura bajo su propia raíz. Los archivos que ya están en disco
/// <b>no se mueven ni se renombran</b>: esta estructura aplica a partir de su entrada en vigor.
/// </para>
/// </remarks>
public static class BatchFolderResolver
{
    /// <summary>Nombre de la carpeta del respaldo cuando no hay carpeta de salida configurada.</summary>
    public const string LegacyBackupFolderName = "Respaldo";

    /// <summary>Los doce meses en español y en mayúsculas, en el orden de <see cref="DateTime.Month"/>.</summary>
    public static IReadOnlyList<string> MonthFolders { get; } =
    [
        "ENERO", "FEBRERO", "MARZO", "ABRIL", "MAYO", "JUNIO",
        "JULIO", "AGOSTO", "SEPTIEMBRE", "OCTUBRE", "NOVIEMBRE", "DICIEMBRE",
    ];

    /// <summary>Nombre de la carpeta del mes: su nombre en español y en mayúsculas, por ejemplo <c>NOVIEMBRE</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">El mes no está entre 1 y 12.</exception>
    public static string MonthFolder(int month)
    {
        if (month is < 1 or > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(month), month, "El mes va de 1 a 12.");
        }

        return MonthFolders[month - 1];
    }

    /// <summary>Número del mes de 1 a 12 a partir del nombre de su carpeta; 0 si no es uno de los doce meses.</summary>
    public static int MonthNumber(string? monthFolder)
    {
        if (string.IsNullOrWhiteSpace(monthFolder))
        {
            return 0;
        }

        int index = MonthFolders.ToList().FindIndex(
            name => string.Equals(name, monthFolder.Trim(), StringComparison.OrdinalIgnoreCase));

        return index + 1;
    }

    /// <summary>
    /// La carpeta del día de la ejecución: <c>&lt;raíz&gt;\AAAA\MES\DÍA</c>, con el año, el mes en letras y el día
    /// sin ceros de la fecha de creación del lote, en hora local.
    /// </summary>
    public static string DayFolder(string root, DateTime createdAtLocal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        return Path.Combine(
            root.Trim(),
            createdAtLocal.Year.ToString("0000", CultureInfo.InvariantCulture),
            MonthFolder(createdAtLocal.Month),
            createdAtLocal.Day.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// La carpeta de un lote: <c>&lt;raíz&gt;\AAAA\MES\DÍA\CÓDIGO DEL LOTE</c>. Es la misma para los PDFs, el
    /// respaldo y el informe; con la raíz de descartados, la de los descartados.
    /// </summary>
    public static string BatchFolder(string root, DateTime createdAtLocal, string batchCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchCode);

        return Path.Combine(DayFolder(root, createdAtLocal), batchCode.Trim());
    }

    /// <summary>
    /// S143 (§2.28 r9): la carpeta de un lote descartado, con la misma estructura que la de salida bajo la raíz de
    /// descartados: <c>&lt;Descartados&gt;\AAAA\MES\DÍA\CÓDIGO DEL LOTE</c>.
    /// </summary>
    public static string DiscardedBatchFolder(string discardedRoot, DateTime createdAtLocal, string batchCode) =>
        BatchFolder(discardedRoot, createdAtLocal, batchCode);

    /// <summary>
    /// S143 (§2.12.1 y §2.28 r15): la carpeta donde va el respaldo verificado de la PLANILLA. Con carpeta de salida
    /// configurada y lote registrado es la carpeta del lote, junto a los PDFs y al informe. Sin carpeta de salida
    /// —la fase 2 escribe igual— se conserva el comportamiento de siempre: <c>Respaldo\AAAA\MM</c> junto a la
    /// PLANILLA, con el período de su hoja.
    /// </summary>
    public static string BackupFolder(
        string? outputFolder,
        string? batchCode,
        DateTime? createdAtLocal,
        string planillaPath,
        int periodYear,
        int periodMonth)
    {
        if (UsesBatchFolder(outputFolder, batchCode, createdAtLocal))
        {
            return BatchFolder(outputFolder!.Trim(), createdAtLocal!.Value, batchCode!);
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(planillaPath);

        return Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(planillaPath)) ?? ".",
            LegacyBackupFolderName,
            periodYear.ToString("0000", CultureInfo.InvariantCulture),
            periodMonth.ToString("00", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Verdadero cuando el respaldo va en la carpeta del lote: hace falta carpeta de salida configurada y el lote
    /// registrado con su fecha de creación.
    /// </summary>
    public static bool UsesBatchFolder(string? outputFolder, string? batchCode, DateTime? createdAtLocal) =>
        !string.IsNullOrWhiteSpace(outputFolder)
        && !string.IsNullOrWhiteSpace(batchCode)
        && createdAtLocal is not null;
}
