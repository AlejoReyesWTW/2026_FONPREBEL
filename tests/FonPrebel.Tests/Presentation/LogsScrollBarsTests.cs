using System.IO;
using Xunit;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// A94: los tres paneles de log ofrecen una barra de desplazamiento vertical **visible**.
/// Automática no alcanza: aparece sólo cuando el texto desborda, y el analista necesita saber
/// que puede volver atrás en la bitácora, no únicamente mirar el final.
/// </summary>
public sealed class LogsScrollBarsTests
{
    [Fact]
    public void The_three_log_panels_show_a_visible_vertical_scroll_bar()
    {
        string xaml = File.ReadAllText(Path.Combine(
            RepositoryRoot(), "src", "Fonprebel", "Presentation", "Views", "LogsView.xaml"));

        int visible = xaml.Split("VerticalScrollBar=\"Visible\"").Length - 1;

        Assert.Equal(3, visible);
    }

    [Fact]
    public void The_copyable_text_view_offers_the_scroll_bar_as_a_property()
    {
        string xaml = File.ReadAllText(Path.Combine(
            RepositoryRoot(), "src", "Fonprebel", "Presentation", "Views", "Shared", "CopyableTextView.xaml"));

        // La barra del panel se pide desde afuera; el control no decide por su cuenta que sea fija.
        Assert.Contains("VerticalScrollBar", xaml, StringComparison.Ordinal);
        Assert.Contains("AncestorType={x:Type local:CopyableTextView}", xaml, StringComparison.Ordinal);
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null &&
               !Directory.Exists(Path.Combine(directory.FullName, "src", "Fonprebel")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return directory!.FullName;
    }
}
