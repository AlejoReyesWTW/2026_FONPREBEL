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
/// <c>&lt;raíz&gt;\PDFs\AAAA\MES\DÍA\CÓDIGO</c> los PDFs y <c>&lt;raíz&gt;\PDFs\Descartados\AAAA\MES\DÍA\CÓDIGO</c>
/// los descartados, dentro de la carpeta de los PDFs (S163, estructura corregida del analista); <c>&lt;raíz&gt;\Respaldo\
/// AAAA\MES\DÍA\&lt;nombre original&gt; &lt;CÓDIGO&gt;.xlsx</c> la copia del Excel de insumos, llamada como el archivo original
/// con el código del lote al final (S164), de modo que dos corridas del mismo día no se pisen y cada lote restaura
/// el respaldo de su propia ejecución; <c>&lt;raíz&gt;\Reportes\AAAA\MES\DÍA\CÓDIGO</c> el informe de notificaciones
/// (S163), sin carpeta de descartados porque un informe sólo existe si el proceso terminó. Si el analista
/// configuró una ruta de reportes propia, la subcarpeta <c>Reportes</c> se crea igual dentro de esa ruta (S164):
/// <see cref="ReportsRoot"/>. La carpeta <c>Logs</c> de la bitácora comparte la raíz y la resuelve <c>AppPaths</c>
/// (T106), no este resolvedor.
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

    /// <summary>S163 y S164: nombre de la subcarpeta de los reportes, dentro de la carpeta donde se crean.</summary>
    public const string ReportsFolderName = "Reportes";

    /// <summary>
    /// S163 (estructura corregida del analista): nombre de la subcarpeta de los descartados, dentro de la carpeta de
    /// los PDFs y ya no al lado: <c>&lt;raíz&gt;\PDFs\Descartados\…</c>.
    /// </summary>
    public const string DiscardedFolderName = "Descartados";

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
    /// S143 y S163 (estructura corregida del analista): la carpeta de un lote descartado, con la misma estructura
    /// bajo la subcarpeta de descartados <b>dentro de la carpeta de los PDFs</b> de la raíz de salida:
    /// <c>&lt;raíz de salida&gt;\PDFs\Descartados\AAAA\MES\DÍA\CÓDIGO DEL LOTE</c>. La carpeta de descartados de
    /// primer nivel, al lado de <c>PDFs</c>, ya no existe. Es la que usan el descarte de la corrida y las pruebas;
    /// con una carpeta de descartados configurada, la vista le pasa esa como raíz.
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

    /// <summary>
    /// S164: nombre del respaldo de un lote —el del archivo de insumos original, con el código del lote añadido
    /// al final, antes de la extensión—: <c>BD JUBILADOS LOT-048.xlsx</c>. Si el original ya trae su marca de
    /// tiempo en el nombre, se conserva tal cual y sólo se añade el código. El nombre no lleva una hora propia:
    /// el código del lote ya distingue los respaldos de un mismo día. Ya no existe el nombre
    /// <c>Respaldos &lt;CÓDIGO&gt;.xlsx</c> de la 0.59 (S158).
    /// </summary>
    /// <exception cref="ArgumentException">El código del lote o el nombre del original están vacíos.</exception>
    public static string BackupFileName(string batchCode, string originalFileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(originalFileName);

        string stem = Path.GetFileNameWithoutExtension(originalFileName.Trim());

        if (stem.Length == 0)
        {
            stem = originalFileName.Trim();
        }

        return $"{stem} {batchCode.Trim()}.xlsx";
    }

    /// <summary>
    /// S164: ruta exacta del respaldo de un lote, la que se le pasa al escritor antes de tocar la PLANILLA:
    /// <c>&lt;raíz de salida&gt;\Respaldo\AAAA\MES\DÍA\&lt;nombre original&gt; &lt;CÓDIGO&gt;.xlsx</c>.
    /// </summary>
    public static string BackupPath(
        string outputRoot,
        DateTime createdAtLocal,
        string batchCode,
        string originalFileName) =>
        Path.Combine(BackupFolder(outputRoot, createdAtLocal), BackupFileName(batchCode, originalFileName));

    /// <summary>
    /// S158: raíz del respaldo de una corrida. La carpeta de salida configurada manda; sin ella —las fases 1 y 2
    /// corren igual— se usa la salida local de la aplicación (<c>%LOCALAPPDATA%\FonPrebel\Salida</c>).
    /// </summary>
    /// <exception cref="ArgumentException">Ni la carpeta de salida ni la local tienen valor.</exception>
    public static string BackupRoot(string? outputFolder, string? localOutputFolder) =>
        Root(outputFolder, localOutputFolder)
        ?? throw new ArgumentException(
            "Hace falta la carpeta de salida configurada o la carpeta local de la aplicación.",
            nameof(localOutputFolder));

    /// <summary>
    /// S163 y S164: la carpeta donde se crean los reportes de un lote. La regla es una sola para escribir el
    /// informe (fase 5) y para buscarlo (el botón de descarga del Historial): <b>la subcarpeta
    /// <see cref="ReportsFolderName"/> se crea siempre</b> dentro de la carpeta donde van los informes —campo
    /// vacío ⇒ <c>&lt;raíz de salida&gt;\Reportes\</c>, o de la salida local si no hay carpeta de salida—; campo
    /// con valor X ⇒ <c>X\Reportes\</c> (con la carpeta de salida puesta, los informes quedan en
    /// <c>&lt;raíz de salida&gt;\Reportes\…</c>); y si X <b>ya termina</b> en <c>Reportes</c>, no se añade otra
    /// (nada de <c>…\Reportes\Reportes\</c>). La fase 5 ya no se bloquea por falta de ruta. Nula cuando no hay
    /// ningún lugar donde resolverla.
    /// </summary>
    public static string? ReportsRoot(string? configuredReportsFolder, string? outputFolder, string? localOutputFolder)
    {
        string? root = !string.IsNullOrWhiteSpace(configuredReportsFolder)
            ? configuredReportsFolder.Trim()
            : Root(outputFolder, localOutputFolder);

        return root is null ? null : ReportsFolderOf(root);
    }

    /// <summary>
    /// S164: la carpeta de los reportes dentro de la carpeta dada: la subcarpeta <see cref="ReportsFolderName"/>
    /// se crea siempre; si la ruta ya termina en <c>Reportes</c> —con cualquier formato de barra, con separador
    /// final o en minúsculas—, se usa tal cual y no se duplica.
    /// </summary>
    public static string ReportsFolderOf(string reportsFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportsFolder);

        string trimmed = reportsFolder.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        return string.Equals(Path.GetFileName(trimmed), ReportsFolderName, StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : Path.Combine(trimmed, ReportsFolderName);
    }

    /// <summary>La raíz de las salidas: la carpeta configurada o, sin ella, la salida local; nula si faltan las dos.</summary>
    private static string? Root(string? outputFolder, string? localOutputFolder) =>
        !string.IsNullOrWhiteSpace(outputFolder)
            ? outputFolder.Trim()
            : !string.IsNullOrWhiteSpace(localOutputFolder)
                ? localOutputFolder.Trim()
                : null;

    /// <summary>
    /// S163 (estructura corregida del analista): la raíz de los descartados por omisión, <b>dentro de la carpeta de
    /// los PDFs</b>: <c>&lt;raíz de salida&gt;\PDFs\Descartados</c>, o la misma subcarpeta bajo la salida local si no
    /// hay carpeta de salida. La carpeta de descartados de primer nivel, al lado de <c>PDFs</c>, ya no existe.
    /// </summary>
    public static string? DiscardRoot(string? outputFolder, string? localOutputFolder)
    {
        string? root = Root(outputFolder, localOutputFolder);

        return root is null ? null : Path.Combine(root, PdfFolderName, DiscardedFolderName);
    }
}
