using System.Globalization;
using System.IO;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using Xunit;

namespace FonPrebel.Tests.Logging;

/// <summary>
/// S159 (spec 0.57, reglas 2 y 3): el localizador del día mira primero la estructura nueva
/// (<c>Logs\AAAA\MES EN LETRAS\DÍA\</c>, dentro de la raíz de las salidas) y, si el día no tiene nada ahí, la
/// carpeta antigua (<c>%LOCALAPPDATA%\FonPrebel\Logs\AAAA-MM-DD\</c>); y dice si hay algo o si no hay nada para
/// ese día.
/// </summary>
public sealed class LogFileLocatorTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static string NewDayFolder(string root, DateOnly day) =>
        Path.Combine(
            root,
            "Salida",
            "Logs",
            day.Year.ToString("0000", CultureInfo.InvariantCulture),
            BatchFolderResolver.MonthFolder(day.Month),
            day.Day.ToString(CultureInfo.InvariantCulture));

    private static string OldDayFolder(string root, DateOnly day) =>
        Path.Combine(root, "Logs", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    [Fact]
    public void The_day_with_logs_in_the_new_structure_is_located_in_the_new_day_folder()
    {
        AppPaths paths = new(_temp.Path);
        DateOnly day = new(2026, 12, 22);
        string folder = NewDayFolder(_temp.Path, day);
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "ejecucion.log");
        File.WriteAllLines(file, ["ejecución del día"]);

        LogDayLocation located = LogFileLocator.Locate(paths, day);

        Assert.Equal(day, located.Day);
        Assert.True(located.HasLogs, "El día tiene su bitácora en la estructura nueva.");
        Assert.False(located.IsEmpty);
        Assert.False(located.IsLegacyFolder);
        Assert.Equal(folder, located.Folder);
        Assert.Equal(file, located.Files[0].Path);
    }

    [Fact]
    public void A_day_with_only_old_logs_is_located_in_the_old_day_folder()
    {
        AppPaths paths = new(_temp.Path);
        DateOnly day = new(2026, 11, 6);
        string oldFolder = OldDayFolder(_temp.Path, day);
        Directory.CreateDirectory(oldFolder);
        string oldFile = Path.Combine(oldFolder, "ejecucion.log");
        File.WriteAllLines(oldFile, ["ejecución de la carpeta antigua"]);

        LogDayLocation located = LogFileLocator.Locate(paths, day);

        Assert.True(located.HasLogs, "El día tiene su bitácora en la carpeta antigua: hay algo que mostrar.");
        Assert.False(located.IsEmpty);
        Assert.True(located.IsLegacyFolder);
        Assert.Equal(oldFolder, located.Folder);
        Assert.Equal(oldFile, located.Files[0].Path);
        Assert.False(
            File.Exists(Path.Combine(NewDayFolder(_temp.Path, day), "ejecucion.log")),
            "Leer la carpeta antigua no puede copiar nada a la estructura nueva.");
    }

    [Fact]
    public void The_new_day_folder_is_located_first_when_the_day_has_logs_in_both_structures()
    {
        AppPaths paths = new(_temp.Path);
        DateOnly day = new(2026, 11, 7);
        string oldFolder = OldDayFolder(_temp.Path, day);
        string newFolder = NewDayFolder(_temp.Path, day);
        Directory.CreateDirectory(oldFolder);
        Directory.CreateDirectory(newFolder);
        File.WriteAllLines(Path.Combine(oldFolder, "ejecucion.log"), ["la de antes"]);
        string newFile = Path.Combine(newFolder, "ejecucion.log");
        File.WriteAllLines(newFile, ["la de ahora"]);

        LogDayLocation located = LogFileLocator.Locate(paths, day);

        Assert.True(located.HasLogs);
        Assert.False(located.IsLegacyFolder);
        Assert.Equal(newFolder, located.Folder);
        Assert.Equal(newFile, located.Files[0].Path);
    }

    [Fact]
    public void A_day_without_logs_in_either_structure_says_there_is_nothing_for_that_day()
    {
        AppPaths paths = new(_temp.Path);
        DateOnly day = new(2019, 3, 7);

        LogDayLocation located = LogFileLocator.Locate(paths, day);

        Assert.False(located.HasLogs, "Sin bitácoras en ninguna estructura, no hay nada para ese día.");
        Assert.True(located.IsEmpty);
        Assert.False(located.IsLegacyFolder);
        Assert.Equal(NewDayFolder(_temp.Path, day), located.Folder);
        Assert.All(located.Files, file => Assert.False(File.Exists(file.Path)));
    }
}
