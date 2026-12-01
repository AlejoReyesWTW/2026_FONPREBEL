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

    /// <summary>Carpeta del lote dentro de los descartados: una subcarpeta con el código del lote.</summary>
    /// <param name="discardedFolder">Carpeta de descartados ya resuelta.</param>
    /// <param name="batchCode">Código legible del lote; da nombre a la subcarpeta.</param>
    public static string BatchFolder(string discardedFolder, string batchCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(discardedFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(batchCode);

        return Path.Combine(discardedFolder, batchCode.Trim());
    }
}
