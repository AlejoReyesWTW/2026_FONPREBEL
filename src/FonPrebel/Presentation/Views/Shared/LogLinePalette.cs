using System.Windows.Media;
using FonPrebel.Infrastructure.Logging;

namespace FonPrebel.Presentation.Views.Shared;

/// <summary>
/// Colores de una línea de bitácora (§2.29, spec 0.29, regla 2): la información en el color de texto normal,
/// las advertencias en ámbar y los errores en rojo.
/// </summary>
/// <remarks>
/// La severidad se lee del nivel que el formato de la bitácora ya escribe en el segundo campo de la línea —el
/// mismo que se ve en el archivo—: no se adivina por palabras del mensaje. En la bitácora de inconsistencias el
/// llamador pide todo en ámbar, porque todo lo que hay ahí es una inconsistencia.
/// </remarks>
internal static class LogLinePalette
{
    /// <summary>Color del texto normal: información.</summary>
    internal static readonly Color InfoColor = Color.FromRgb(0x1F, 0x1F, 0x1F);

    /// <summary>Color de una advertencia: ámbar.</summary>
    internal static readonly Color WarningColor = Color.FromRgb(0xB4, 0x53, 0x09);

    /// <summary>Color de un error: rojo.</summary>
    internal static readonly Color ErrorColor = Color.FromRgb(0xC4, 0x2B, 0x1C);

    /// <summary>Color del texto normal en el tema oscuro: claro, legible sobre fondo oscuro (§2.29, S77).</summary>
    internal static readonly Color InfoColorDark = Color.FromRgb(0xE8, 0xE8, 0xE8);

    /// <summary>Color de una advertencia en el tema oscuro: ámbar claro.</summary>
    internal static readonly Color WarningColorDark = Color.FromRgb(0xF5, 0xB8, 0x5C);

    /// <summary>Color de un error en el tema oscuro: rojo claro.</summary>
    internal static readonly Color ErrorColorDark = Color.FromRgb(0xFF, 0x7B, 0x72);

    private static readonly Brush Info = Frozen(InfoColor);

    private static readonly Brush Warning = Frozen(WarningColor);

    private static readonly Brush Error = Frozen(ErrorColor);

    private static readonly Brush InfoDark = Frozen(InfoColorDark);

    private static readonly Brush WarningDark = Frozen(WarningColorDark);

    private static readonly Brush ErrorDark = Frozen(ErrorColorDark);

    /// <summary>
    /// S80/T28: si el color de texto heredado del control es claro, el tema es oscuro. Se decide por el color
    /// real del texto y no por el estado del gestor de temas, que en el instante del repintado puede no estar
    /// actualizado.
    /// </summary>
    internal static bool IsDarkForeground(Color foreground) =>
        (((0.299 * foreground.R) + (0.587 * foreground.G) + (0.114 * foreground.B)) / 255.0) > 0.5;

    /// <summary>El pincel que le corresponde a la línea, según su nivel y el modo del panel.</summary>
    internal static Brush ForLine(string? line, bool allWarnings, bool dark = false)
    {
        if (allWarnings)
        {
            return dark ? WarningDark : Warning;
        }

        if (dark)
        {
            return LevelOf(line) switch
            {
                "ERROR" or "CRITICO" => ErrorDark,
                "AVISO" => WarningDark,
                _ => InfoDark,
            };
        }

        return LevelOf(line) switch
        {
            "ERROR" or "CRITICO" => Error,
            "AVISO" => Warning,
            _ => Info,
        };
    }

    /// <summary>El nivel de la línea, el segundo campo del formato de la bitácora; vacío si no lo trae.</summary>
    internal static string LevelOf(string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return string.Empty;
        }

        int first = line.IndexOf(FonPrebelLogLineFormatter.Separator, StringComparison.Ordinal);

        if (first < 0)
        {
            return string.Empty;
        }

        int start = first + FonPrebelLogLineFormatter.Separator.Length;
        int second = line.IndexOf(
            FonPrebelLogLineFormatter.Separator,
            start,
            StringComparison.Ordinal);

        string level = second < 0 ? line[start..] : line[start..second];

        return level.Trim().ToUpperInvariant();
    }

    private static Brush Frozen(Color color)
    {
        SolidColorBrush brush = new(color);

        brush.Freeze();

        return brush;
    }
}
