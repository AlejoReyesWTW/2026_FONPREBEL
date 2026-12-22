using System.Globalization;
using System.IO;

namespace FonPrebel.Application.Services;

/// <summary>
/// S143 y S158 (§2.12.2, §2.28 r9 y r15): <b>el único lugar donde se calculan las carpetas de un lote</b> —la de
/// los PDFs, la del respaldo verificado, la del informe de notificaciones y la de los descartados—, para que
/// ninguna de esas piezas pueda divergir de las demás.
/// </summary>
/// <remarks>
/// <para>
/// La estructura del analista (spec 0.57): bajo la <b>raíz de salida</b> —la carpeta que él configura— hay una
/// subcarpeta por tipo de archivo, y dentro la estructura de la ejecución
/// <c>&lt;AAAA&gt;\&lt;MES&gt;\&lt;DÍA&gt;\&lt;CÓDIGO DEL LOTE&gt;</c>, con el año, el mes y el día de la <b>fecha
/// de creación del lote</b> —la del inicio de su ejecución—, el mes con su nombre en español y en mayúsculas
/// (ENERO…DICIEMBRE) y el día sin ceros (7, 22). Todo lo que produce el lote se escribe siempre con esa estructura,
/// aunque la corrida cruce la medianoche.
/// </para>
/// <para>
/// <c>&lt;raíz&gt;\PDFs\AAAA\MES\DÍA\CÓDIGO</c> los PDFs; <c>&lt;raíz&gt;\Respaldo\AAAA\MES\DÍA\Respaldos
/// CÓDIGO.xlsx</c> la copia del Excel de insumos, con el código del lote en el nombre, de modo que dos corridas del
/// mismo día no se pisen y cada lote restaura el respaldo de su propia ejecución; <c>&lt;raíz&gt;\Descartados\AAAA\
/// MES\DÍA\CÓDIGO</c> los PDFs descartados; y los informes de notificaciones van en la <b>ruta de informes</b>
/// configurada, con esta misma estructura. La carpeta <c>Logs</c> de la bitácora comparte la raíz y la resuelve
/// <c>AppPaths</c> (T106), no este resolvedor.
/// </para>
/// <para>
/// Los archivos que ya están en disco <b>no se mueven ni se renombran</b>: esta estructura aplica a partir de su
/// entrada en vigor.
/// </para>
/// </remarks>
public static class BatchFolderResolver
{
    /// <summary>Nombre de la subcarpeta de los PDFs dentro de la raíz de salida.</summary>
    public const string PdfFolderName = "PDFs";

    /// <summary>Nombre de la subcarpeta del respaldo dentro de la raíz de salida.</summary>
    public const string BackupFolderName = "Respaldo";

    /// <summary>Prefijo del nombre del archivo de respaldo; el código del lote completa el nombre.</summary>
    public const string BackupFilePrefix = "Respaldos";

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
    /// La carpeta de los PDFs de un lote: <c>&lt;raíz de salida&gt;\PDFs\AAAA\MES\DÍA\CÓDIGO DEL LOTE</c>. Es la que
    /// resuelve la fase 3; con la raíz de informes, <see cref="ReportBatchFolder"/>; con la de descartados,
    /// <see cref="DiscardedBatchFolder"/>.
    /// </summary>
    public static string BatchFolder(string outputRoot, DateTime createdAtLocal, string batchCode) =>
        ReportBatchFolder(Path.Combine(outputRoot.Trim(), PdfFolderName), createdAtLocal, batchCode);

    /// <summary>
    /// La carpeta de un lote bajo una raíz dada: <c>&lt;raíz&gt;\AAAA\MES\DÍA\CÓDIGO DEL LOTE</c>, sin subcarpeta de
    /// tipo. Es la de los informes de notificaciones dentro de la ruta de informes.
    /// </summary>
    public static string ReportBatchFolder(string root, DateTime createdAtLocal, string batchCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchCode);

        return Path.Combine(DayFolder(root, createdAtLocal), batchCode.Trim());
    }

    /// <summary>
    /// S143 (§2.28 r9): la carpeta de un lote descartado, con la misma estructura bajo la raíz de descartados:
    /// <c>&lt;Descartados&gt;\AAAA\MES\DÍA\CÓDIGO DEL LOTE</c>.
    /// </summary>
    public static string DiscardedBatchFolder(string discardedRoot, DateTime createdAtLocal, string batchCode) =>
        ReportBatchFolder(discardedRoot, createdAtLocal, batchCode);

    /// <summary>
    /// S158: la carpeta del respaldo de un día dentro de la raíz de salida:
    /// <c>&lt;raíz de salida&gt;\Respaldo\AAAA\MES\DÍA</c>. Ahí van los respaldos de todos los lotes de ese día, uno
    /// por lote.
    /// </summary>
    public static string BackupFolder(string outputRoot, DateTime createdAtLocal) =>
        Path.Combine(Path.Combine(outputRoot.Trim(), BackupFolderName), Path.Combine(
            createdAtLocal.Year.ToString("0000", CultureInfo.InvariantCulture),
            MonthFolder(createdAtLocal.Month),
            createdAtLocal.Day.ToString(CultureInfo.InvariantCulture)));

    /// <summary>S158: nombre del respaldo de un lote: <c>Respaldos &lt;CÓDIGO DEL LOTE&gt;.xlsx</c>.</summary>
    public static string BackupFileName(string batchCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchCode);

        return $"{BackupFilePrefix} {batchCode.Trim()}.xlsx";
    }

    /// <summary>
    /// S158: ruta exacta del respaldo de un lote, la que se le pasa al escritor antes de tocar la PLANILLA:
    /// <c>&lt;raíz de salida&gt;\Respaldo\AAAA\MES\DÍA\Respaldos CÓDIGO.xlsx</c>.
    /// </summary>
    public static string BackupPath(string outputRoot, DateTime createdAtLocal, string batchCode) =>
        Path.Combine(BackupFolder(outputRoot, createdAtLocal), BackupFileName(batchCode));

    /// <summary>
    /// S158: raíz del respaldo de una corrida. La carpeta de salida configurada manda; sin ella —las fases 1 y 2
    /// corren igual— se usa la salida local de la aplicación (<c>%LOCALAPPDATA%\FonPrebel\Salida</c>).
    /// </summary>
    /// <exception cref="ArgumentException">Ni la carpeta de salida ni la local tienen valor.</exception>
    public static string BackupRoot(string? outputFolder, string? localOutputFolder) =>
        !string.IsNullOrWhiteSpace(outputFolder)
            ? outputFolder.Trim()
            : !string.IsNullOrWhiteSpace(localOutputFolder)
                ? localOutputFolder.Trim()
                : throw new ArgumentException(
                    "Hace falta la carpeta de salida configurada o la carpeta local de la aplicación.",
                    nameof(localOutputFolder));
}
