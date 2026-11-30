using System.IO;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;

namespace FonPrebel.Infrastructure.Excel;

/// <summary>
/// Quinta comprobación de la verificación posterior a la escritura (A88 y S62): el paquete escrito cumple el
/// esquema de Excel. Se ejecuta sobre el temporal, antes del reemplazo, con el validador que trae OpenXml.
/// </summary>
/// <remarks>
/// <para>
/// Comparar valores, fórmulas y combinaciones no alcanza: el archivo que la aplicación entregó tenía todo eso
/// bien y aun así Excel lo abrió como «contenido dañado», lo reparó y dejó la hoja vacía, porque
/// <c>mergeCells</c> quedó después de <c>phoneticPr</c>. El validador ve esa diferencia; la comparación de
/// datos no.
/// </para>
/// <para>
/// Se validan las hojas, que son la única parte que la escritura modifica. El archivo del analista puede traer
/// avisos propios en otras partes —los comentarios heredados, con <c>shapeId</c>, son el caso real— y ésos no
/// los puede introducir esta escritura: rechazarlos dejaría el libro sin poder escribirse nunca.
/// </para>
/// </remarks>
internal static class OpenXmlWorksheetValidation
{
    /// <summary>
    /// Fallas del esquema en las hojas del archivo escrito, en español y con la hoja a la vista. Un archivo que
    /// ni siquiera se puede abrir como paquete también es una falla: la escritura no se puede dar por buena.
    /// </summary>
    internal static List<string> Failures(string path)
    {
        List<string> failures = [];

        try
        {
            using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);
            OpenXmlValidator validator = new();

            foreach (ValidationErrorInfo error in validator.Validate(document))
            {
                if (error.Part is WorksheetPart part)
                {
                    failures.Add(
                        $"La hoja «{SheetNameOf(document, part)}» del archivo escrito no cumple el esquema de " +
                        $"Excel: {error.Description}");
                }
            }
        }
        catch (Exception exception) when (exception is OpenXmlPackageException or InvalidDataException or IOException)
        {
            failures.Add(
                $"No se pudo validar el archivo escrito contra el esquema de Excel: {exception.Message}");
        }

        return failures;
    }

    /// <summary>Nombre de la hoja de esa parte, o su ruta en el paquete si el libro no la declara.</summary>
    private static string SheetNameOf(SpreadsheetDocument document, WorksheetPart part)
    {
        WorkbookPart? workbookPart = document.WorkbookPart;
        string name = part.Uri.ToString();

        if (workbookPart is null)
        {
            return name;
        }

        Sheet? sheet = workbookPart.Workbook.Sheets?.Elements<Sheet>()
            .FirstOrDefault(candidate => candidate.Id?.Value == workbookPart.GetIdOfPart(part));

        return sheet?.Name?.Value ?? name;
    }
}
