using System.IO;
using FonPrebel.Infrastructure.FileStorage;

namespace FonPrebel.Infrastructure.Logging;

/// <summary>
/// Dónde quedó el día de bitácoras: la carpeta en la que están sus archivos, si son los de la estructura nueva o
/// los de la carpeta antigua, y las tres bitácoras resueltas.
/// </summary>
/// <param name="Day">El día consultado.</param>
/// <param name="Folder">La carpeta donde están los archivos del día; la nueva cuando no hay ninguno.</param>
/// <param name="IsLegacyFolder">Verdadero cuando lo que hay del día está sólo en la carpeta antigua.</param>
/// <param name="Files">Las tres bitácoras resueltas, en el orden de la pantalla.</param>
public sealed record LogDayLocation(
    DateOnly Day,
    string Folder,
    bool IsLegacyFolder,
    IReadOnlyList<LogFileLocation> Files)
{
    /// <summary>Verdadero cuando al menos una de las tres bitácoras del día existe en disco.</summary>
    public bool HasLogs => Files.Any(file => File.Exists(file.Path));

    /// <summary>Verdadero cuando el día no tiene ninguna bitácora en ninguna de las dos estructuras.</summary>
    public bool IsEmpty => !HasLogs;
}

/// <summary>
/// S159 (spec 0.57, reglas 2 y 3): el localizador del día de bitácoras. Mira primero la estructura nueva
/// (<c>Logs\AAAA\MES EN LETRAS\DÍA\</c>) y, si el día no tiene nada ahí, la carpeta antigua
/// (<c>Logs\AAAA-MM-DD\</c>); y distingue «hay algo» de «no hay nada para ese día».
/// </summary>
/// <remarks>
/// Es de sólo lectura y no mueve, copia ni borra nada: la carpeta antigua se deja donde está. Quien necesite saber
/// cuál es la ruta de un día la pide a <see cref="AppPaths.LogsDayDirectory"/>, que es el único lugar donde esa ruta
/// se decide; acá sólo se responde qué hay escrito para el día.
/// </remarks>
public static class LogFileLocator
{
    /// <summary>Localiza las bitácoras del día indicado, mirando la estructura nueva antes que la antigua.</summary>
    public static LogDayLocation Locate(AppPaths paths, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(paths);

        IReadOnlyList<LogFileLocation> files = LogFileCatalog.All(paths, day);
        string newFolder = paths.LogsDayDirectory(day);
        string legacyFolder = paths.LogsLegacyDayDirectory(day);

        IReadOnlyList<string> folders = files
            .Where(file => File.Exists(file.Path))
            .Select(file => Path.GetDirectoryName(file.Path) ?? string.Empty)
            .ToList();

        bool isLegacyFolder = folders.Count > 0 && folders.All(folder => IsSameFolder(folder, legacyFolder));
        string folder = isLegacyFolder ? legacyFolder : newFolder;

        return new LogDayLocation(day, folder, isLegacyFolder, files);
    }

    private static bool IsSameFolder(string left, string right) =>
        string.Equals(
            left.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            right.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
}
