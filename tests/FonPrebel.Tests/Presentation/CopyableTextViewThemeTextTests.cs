using System.IO;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// S82/T30: el texto de los controles copiables (bitácoras y mini-logs) toma el color de texto del tema
/// (<c>TextFillColorPrimaryBrush</c>) en vez del negro por omisión; en tema oscuro se ve claro.
/// </summary>
public sealed class CopyableTextViewThemeTextTests
{
    [Fact]
    public void The_plain_text_box_and_the_colored_box_take_the_themed_text_color()
    {
        string xaml = File.ReadAllText(Path.Combine(
            RepositoryRoot(), "src", "FonPrebel", "Presentation", "Views", "Shared", "CopyableTextView.xaml"));

        Assert.Equal(2, CountOf(xaml, "Property=\"Foreground\" Value=\"{DynamicResource TextFillColorPrimaryBrush}\""));
        Assert.Contains("x:Key=\"CopyableTextBox\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"CopyableRichTextBox\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"EmptyTextBlock\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Foreground=\"{DynamicResource TextFillColorPrimaryBrush}\"", xaml, StringComparison.Ordinal);
    }

    private static int CountOf(string text, string value)
    {
        int count = 0;
        int index = 0;

        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null &&
               !Directory.Exists(Path.Combine(directory.FullName, "src", "FonPrebel")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return directory!.FullName;
    }
}
