using System.Globalization;
using System.IO;

namespace FonPrebel.Application.Services;

/// <summary>
/// §2.28 regla 12: dónde viven los PDFs de una corrida cancelada. La carpeta se configura en la misma sección de
/// PDFs de la pantalla Configuración; vacía significa <c>Descartados</c> dentro de la carpeta de salida y, si
/// tampoco hay carpeta de salida, dentro de la carpeta local de la aplicación. Nunca se mezclan con los válidos.
/// </summary>
public static class DiscardedFolderPolicy
{
    /// <summary>Nombre de la subcarpeta por omisión: los descartados no se guardan sueltos.</summary>
    public const string DefaultFolderName = "Descartados";

    /// <summary>
    /// Resuelve la carpeta de descartados en el orden del §2.28 regla 12: la configurada, si no la subcarpeta por
    /// omisión dentro de la de salida, y si tampoco hay carpeta de salida, dentro de la carpeta local.
    /// </summary>
    /// <param name="configured">Valor del campo «Carpeta de PDFs descartados»; vacío o nulo usa el valor por omisión.</param>
    /// <param name="outputFolder">Carpeta de salida configurada; vacía o nula pasa a la carpeta local.</param>
    /// <param name="applicationFolder">Carpeta local de la aplicación, último lugar posible.</param>
    public static string Resolve(string? configured, string? outputFolder, string? applicationFolder) =>
        !string.IsNullOrWhiteSpace(configured)
            ? configured.Trim()
            : Path.Combine(Usable(outputFolder) ?? Usable(applicationFolder) ?? string.Empty, DefaultFolderName);

    private static string? Usable(string? folder) => string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();

    /// <summary>
    /// §2.28 r9 y r15: la carpeta del período dentro de los descartados, con dos carpetas —año y mes en número de
    /// dos dígitos—, por ejemplo <c>Descartados\2026\12</c>.
    /// </summary>
    /// <param name="discardedFolder">Carpeta de descartados ya resuelta.</param>
    /// <param name="periodYear">Año del período de la PLANILLA.</param>
    /// <param name="periodMonth">Mes del período, de 1 a 12.</param>
    public static string PeriodFolder(string discardedFolder, int periodYear, int periodMonth)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(discardedFolder);

        return Path.Combine(
            discardedFolder,
            periodYear.ToString("0000", CultureInfo.InvariantCulture),
            periodMonth.ToString("00", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// S112 (§2.28 r9): la subcarpeta del lote dentro de la carpeta de descartados del período, con su código
    /// legible: <c>Descartados\AAAA\MM\AAAA-MM-NNN</c>.
    /// </summary>
    public static string BatchFolder(string periodFolder, string batchCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(periodFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(batchCode);

        return Path.Combine(periodFolder, batchCode.Trim());
    }

    /// <summary>
    /// §2.28 r9: la carpeta libre para el descarte del período. Si la carpeta del mes ya existe se usa la
    /// siguiente enumerada, empezando por <c>(1)</c>: <c>12 (1)</c>, <c>12 (2)</c>…
    /// </summary>
    public static string NextPeriodFolder(string discardedFolder, int periodYear, int periodMonth)
    {
        string folder = PeriodFolder(discardedFolder, periodYear, periodMonth);

        if (!Directory.Exists(folder))
        {
            return folder;
        }

        int counter = 1;
        string candidate = $"{folder} ({counter})";

        while (Directory.Exists(candidate))
        {
            counter++;
            candidate = $"{folder} ({counter})";
        }

        return candidate;
    }
}
