using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Spreadsheet;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Deja un elemento de primer nivel de la hoja en el puesto que exige el esquema de ECMA-376 (A88 y S62).
/// </summary>
/// <remarks>
/// <para>
/// El orden de los hijos de <c>CT_Worksheet</c> es fijo y Excel no lo tolera: un <c>mergeCells</c> después de
/// <c>phoneticPr</c> le hace abrir el libro como «contenido dañado», repararlo y dejar la hoja vacía. Es lo que
/// pasó con el archivo entregado, porque el contenedor se agregaba al final de la hoja.
/// </para>
/// <para>
/// La lista se escribe con el nombre del elemento y no con su tipo: el nombre es el del esquema y no cambia,
/// mientras que el tipo de OpenXml no siempre se llama igual —<c>&lt;dimension&gt;</c> se lee como
/// <c>SheetDimension</c> y no como <c>Dimension</c>—. Un hijo que la lista no nombra se ignora para ubicar el
/// elemento; si no hay ningún hermano conocido después, se busca el último conocido antes, y sólo si no hay
/// ninguno el elemento va al final.
/// </para>
/// </remarks>
internal static class WorksheetSchemaOrder
{
    /// <summary>Hijos de <c>CT_Worksheet</c>, en el orden que declara el esquema.</summary>
    private static readonly string[] Order =
    [
        "sheetPr",
        "dimension",
        "sheetViews",
        "sheetFormatPr",
        "cols",
        "sheetData",
        "sheetCalcPr",
        "sheetProtection",
        "protectedRanges",
        "scenarios",
        "autoFilter",
        "sortState",
        "dataConsolidate",
        "customSheetViews",
        "mergeCells",
        "phoneticPr",
        "conditionalFormatting",
        "dataValidations",
        "hyperlinks",
        "printOptions",
        "pageMargins",
        "pageSetup",
        "headerFooter",
        "rowBreaks",
        "colBreaks",
        "customProperties",
        "cellWatches",
        "ignoredErrors",
        "smartTags",
        "drawing",
        "legacyDrawing",
        "legacyDrawingHF",
        "picture",
        "oleObjects",
        "controls",
        "webPublishItems",
        "tableParts",
        "extLst",
    ];

    /// <summary>Puesto que no existe en la lista: el hijo no es del esquema de la hoja o no está modelado.</summary>
    private const int Unknown = -1;

    /// <summary>
    /// Pone <paramref name="element"/> en su puesto del esquema, tanto si acaba de crearse como si el archivo lo
    /// traía en el lugar equivocado. Si ya está donde le toca, no lo mueve.
    /// </summary>
    internal static void Place(Worksheet worksheet, OpenXmlElement element)
    {
        int position = PositionOf(element);
        List<OpenXmlElement> siblings = [.. worksheet.ChildElements.Where(child => !ReferenceEquals(child, element))];
        OpenXmlElement? following = siblings.FirstOrDefault(child => PositionOf(child) > position);
        OpenXmlElement? predecessor = siblings.LastOrDefault(child => IsKnown(child) && PositionOf(child) < position);

        if (IsInPlace(element, following, predecessor))
        {
            return;
        }

        if (ReferenceEquals(element.Parent, worksheet))
        {
            element.Remove();
        }

        if (following is not null)
        {
            worksheet.InsertBefore(element, following);
        }
        else if (predecessor is not null)
        {
            worksheet.InsertAfter(element, predecessor);
        }
        else
        {
            worksheet.Append(element);
        }
    }

    /// <summary>Indica si el elemento ya está en el puesto que le corresponde.</summary>
    private static bool IsInPlace(
        OpenXmlElement element,
        OpenXmlElement? following,
        OpenXmlElement? predecessor)
    {
        if (following is not null)
        {
            return ReferenceEquals(following.PreviousSibling(), element);
        }

        if (predecessor is not null)
        {
            return ReferenceEquals(predecessor.NextSibling(), element);
        }

        return false;
    }

    /// <summary>Puesto del elemento en la lista del esquema, o <see cref="Unknown"/> si la lista no lo nombra.</summary>
    private static int PositionOf(OpenXmlElement element) => Array.IndexOf(Order, element.LocalName);

    private static bool IsKnown(OpenXmlElement element) => PositionOf(element) != Unknown;
}
