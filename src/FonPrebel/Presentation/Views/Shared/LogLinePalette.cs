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

    private static readonly Brush Info = Frozen(InfoColor);

    private static readonly Brush Warning = Frozen(WarningColor);

    private static readonly Brush Error = Frozen(ErrorColor);

    /// <summary>El pincel que le corresponde a la línea, según su nivel y el modo del panel.</summary>
    internal static Brush ForLine(string? line, bool allWarnings)
    {
        if (allWarnings)
        {
            return Warning;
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
