using System.Windows.Media;
using FonPrebel.Presentation.Views.Shared;

namespace Fonprebel.Tests.Presentation;

/// <summary>
/// §2.29 (S77): en modo oscuro las líneas de las bitácoras usan la paleta clara —información clara, aviso
/// ámbar claro y error rojo claro—, con contraste suficiente sobre el fondo oscuro y sin confundir severidades.
/// </summary>
public sealed class LogDarkPaletteTests
{
    private const string InfoLine = "2026-12-16 00:02:17 | INFO | Aplicación iniciada — versión 0.1.0.0";
    private const string WarningLine = "2026-12-16 00:02:18 | AVISO | Fase 2 · cruce con diferencias.";
    private const string ErrorLine = "2026-12-16 00:02:19 | ERROR | No se pudo leer el archivo.";

    private static readonly Color DarkBackground = Color.FromRgb(0x1F, 0x1F, 0x1F);

    [Fact]
    public void Dark_palette_paints_each_severity_with_a_distinct_light_color()
    {
        Color info = ColorOf(InfoLine);
        Color warning = ColorOf(WarningLine);
        Color error = ColorOf(ErrorLine);

        Assert.Equal(LogLinePalette.InfoColorDark, info);
        Assert.Equal(LogLinePalette.WarningColorDark, warning);
        Assert.Equal(LogLinePalette.ErrorColorDark, error);

        Assert.NotEqual(info, warning);
        Assert.NotEqual(warning, error);
        Assert.NotEqual(info, error);

        // La paleta oscura no reusa ningún color de la clara: si no, no habría contraste en modo oscuro.
        Assert.NotEqual(LogLinePalette.InfoColor, info);
        Assert.NotEqual(LogLinePalette.WarningColor, warning);
        Assert.NotEqual(LogLinePalette.ErrorColor, error);
    }

    [Fact]
    public void Dark_palette_keeps_the_inconsistency_log_all_amber()
    {
        Assert.Equal(LogLinePalette.WarningColorDark, ((SolidColorBrush)LogLinePalette.ForLine(InfoLine, true, true)).Color);
    }

    [Fact]
    public void Dark_palette_has_enough_contrast_over_the_dark_background()
    {
        foreach (Color color in new[]
                 {
                     LogLinePalette.InfoColorDark, LogLinePalette.WarningColorDark, LogLinePalette.ErrorColorDark,
                 })
        {
            double ratio = Contrast(color, DarkBackground);

            Assert.True(ratio >= 4.5, $"Contraste insuficiente del color {color} sobre el fondo oscuro: {ratio:0.0}:1.");
        }
    }

    [Fact]
    public void A_light_text_foreground_means_dark_theme_and_a_dark_one_means_light_theme()
    {
        Assert.True(LogLinePalette.IsDarkForeground(Color.FromRgb(0xE8, 0xE8, 0xE8)));
        Assert.True(LogLinePalette.IsDarkForeground(Colors.White));
        Assert.False(LogLinePalette.IsDarkForeground(Color.FromRgb(0x1F, 0x1F, 0x1F)));
        Assert.False(LogLinePalette.IsDarkForeground(Colors.Black));
    }

    private static Color ColorOf(string line) =>
        ((SolidColorBrush)LogLinePalette.ForLine(line, allWarnings: false, dark: true)).Color;

    private static double Contrast(Color first, Color second)
    {
        double lighter = Math.Max(Luminance(first), Luminance(second));
        double darker = Math.Min(Luminance(first), Luminance(second));

        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double Luminance(Color color)
    {
        static double Channel(byte value)
        {
            double normalized = value / 255.0;

            return normalized <= 0.03928
                ? normalized / 12.92
                : Math.Pow((normalized + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));
    }
}
