using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Spreadsheet;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Hoja de estilos del informe de notificaciones (T73, S128): el título y las cabeceras en negrita con el verde
/// de Fonprebel —oscuro en el texto y claro suave en el fondo— y las celdas de datos con bordes finos muy claros
/// y ajuste de línea para que el texto largo no se corte.
/// </summary>
public static class NotificationReportStyles
{
    /// <summary>Estilo de la fila que identifica el lote en cada hoja.</summary>
    public const uint TitleStyleIndex = 1;

    /// <summary>Estilo de la fila de encabezados de la tabla.</summary>
    public const uint HeaderStyleIndex = 2;

    /// <summary>Estilo de las celdas de datos de la tabla.</summary>
    public const uint DataStyleIndex = 3;

    /// <summary>Verde oscuro del texto del título y de las cabeceras.</summary>
    public const string TextGreen = "FF2E6B33";

    /// <summary>Verde claro suave del fondo de las cabeceras, alusivo al color de Fonprebel.</summary>
    public const string SoftGreenFill = "FFE4F2E0";

    /// <summary>Verde tenue del borde inferior de las cabeceras.</summary>
    public const string SoftGreenBorder = "FFB7D8B0";

    /// <summary>Gris verdoso muy claro del borde fino de las celdas de datos.</summary>
    public const string LightBorder = "FFE2EDE0";

    /// <summary>Nombre de la fuente por omisión del libro.</summary>
    public const string FontName = "Calibri";

    /// <summary>Hoja de estilos completa del libro, con los tres estilos que usa el informe.</summary>
    public static Stylesheet Create() => new(
        Fonts(),
        Fills(),
        Borders(),
        StyleFormats(),
        CellFormats(),
        CellStyles());

    private static Fonts Fonts() => new(
        new Font(new Bold { Val = false }, new FontSize { Val = 11 }, new Color { Theme = 1U }, new FontName { Val = FontName }),
        new Font(new Bold(), new FontSize { Val = 13 }, new Color { Rgb = TextGreen }, new FontName { Val = FontName }),
        new Font(new Bold(), new FontSize { Val = 11 }, new Color { Rgb = TextGreen }, new FontName { Val = FontName }))
    {
        Count = 3U,
    };

    private static Fills Fills() => new(
        new Fill(new PatternFill { PatternType = PatternValues.None }),
        new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
        new Fill(new PatternFill(
            new ForegroundColor { Rgb = SoftGreenFill },
            new BackgroundColor { Indexed = 64U })
        {
            PatternType = PatternValues.Solid,
        }))
    {
        Count = 3U,
    };

    private static Borders Borders() => new(
        new Border(new LeftBorder(), new RightBorder(), new TopBorder(), new BottomBorder(), new DiagonalBorder()),
        new Border(
            new LeftBorder(),
            new RightBorder(),
            new TopBorder(),
            new BottomBorder(new Color { Rgb = SoftGreenBorder }) { Style = BorderStyleValues.Thin },
            new DiagonalBorder()),
        new Border(
            new LeftBorder(new Color { Rgb = LightBorder }) { Style = BorderStyleValues.Thin },
            new RightBorder(new Color { Rgb = LightBorder }) { Style = BorderStyleValues.Thin },
            new TopBorder(new Color { Rgb = LightBorder }) { Style = BorderStyleValues.Thin },
            new BottomBorder(new Color { Rgb = LightBorder }) { Style = BorderStyleValues.Thin },
            new DiagonalBorder()))
    {
        Count = 3U,
    };

    private static CellStyleFormats StyleFormats() => new(
        new CellFormat { NumberFormatId = 0U, FontId = 0U, FillId = 0U, BorderId = 0U })
    {
        Count = 1U,
    };

    private static CellFormats CellFormats() => new(
        new CellFormat { NumberFormatId = 0U, FontId = 0U, FillId = 0U, BorderId = 0U, FormatId = 0U },
        new CellFormat
        {
            NumberFormatId = 0U,
            FontId = 1U,
            FillId = 0U,
            BorderId = 0U,
            FormatId = 0U,
            ApplyFont = true,
        },
        new CellFormat
        {
            NumberFormatId = 0U,
            FontId = 2U,
            FillId = 2U,
            BorderId = 1U,
            FormatId = 0U,
            ApplyFont = true,
            ApplyFill = true,
            ApplyBorder = true,
            ApplyAlignment = true,
            Alignment = new Alignment
            {
                Horizontal = HorizontalAlignmentValues.Left,
                Vertical = VerticalAlignmentValues.Center,
                WrapText = true,
            },
        },
        new CellFormat
        {
            NumberFormatId = 0U,
            FontId = 0U,
            FillId = 0U,
            BorderId = 2U,
            FormatId = 0U,
            ApplyFont = true,
            ApplyBorder = true,
            ApplyAlignment = true,
            Alignment = new Alignment
            {
                Vertical = VerticalAlignmentValues.Top,
                WrapText = true,
            },
        })
    {
        Count = 4U,
    };

    private static CellStyles CellStyles() => new(
        new CellStyle { Name = "Normal", FormatId = 0U, BuiltinId = 0U })
    {
        Count = 1U,
    };
}
