using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FonPrebel.Tests.Excel;

/// <summary>
/// Lo que el validador del propio OpenXml dice de un libro (A88). La prueba lo llama directo, sin el código del
/// producto, para poder afirmar que un libro está fuera de esquema aunque la aplicación no lo haya mirado.
/// </summary>
internal static class PackageErrors
{
    /// <summary>Todos los avisos del validador sobre el libro, en partes, ruta y descripción.</summary>
    internal static IReadOnlyList<string> All(string path)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);
        OpenXmlValidator validator = new();

        return [.. validator.Validate(document).Select(Error)];
    }

    private static string Error(ValidationErrorInfo error) =>
        $"{error.Part?.Uri} | {error.Path?.XPath} | {error.Description}";
}
