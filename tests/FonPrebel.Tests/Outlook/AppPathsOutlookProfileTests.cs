using System.IO;
using FonPrebel.Infrastructure.FileStorage;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// §2.30 r2 (spec 0.31, S67): el perfil de Edge es propio y persistente, y vive dentro de los datos locales de
/// la aplicación (<c>%LOCALAPPDATA%\FonPrebel\Edge\Outlook</c>). Nada de rutas fuera de la raíz de la aplicación:
/// la prueba usa la raíz temporal de siempre, igual que <c>AppPathsTests</c>.
/// </summary>
public sealed class AppPathsOutlookProfileTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void The_edge_outlook_profile_lives_inside_the_local_data_of_the_application()
    {
        AppPaths paths = new(_temp.Path);

        Assert.Equal("Edge", AppPaths.EdgeFolderName);
        Assert.Equal("Outlook", AppPaths.OutlookProfileFolderName);
        Assert.Equal(Path.Combine(paths.Root, "Edge", "Outlook"), paths.OutlookProfileDirectory);
        Assert.StartsWith(paths.Root, paths.OutlookProfileDirectory, StringComparison.Ordinal);
    }

    [Fact]
    public void The_profile_folder_is_created_when_it_is_queried_and_is_reused_after_a_restart()
    {
        AppPaths first = new(_temp.Path);
        string profile = first.OutlookProfileDirectory;

        Assert.True(Directory.Exists(profile), "La carpeta del perfil de Edge debe crearse al consultarla.");

        // §2.30 r2: el perfil no cambia entre corridas, así que la sesión de Outlook no se pierde al reiniciar.
        AppPaths second = new(_temp.Path);

        Assert.Equal(profile, second.OutlookProfileDirectory);
        Assert.True(Directory.Exists(profile));
    }
}
