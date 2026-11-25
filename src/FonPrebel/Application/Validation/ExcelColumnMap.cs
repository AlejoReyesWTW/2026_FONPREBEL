using System.Globalization;
using System.Text;

namespace FonPrebel.Application.Validation;

/// <summary>
/// Ubica columnas por el nombre de su encabezado, nunca por su posición (Anexo H.3). El archivo real
/// no tiene las mismas columnas en todas las hojas: la hoja de marzo del consolidado trae una novena
/// columna que las demás no tienen.
///
/// La comparación ignora mayúsculas, tildes y espacios repetidos, porque el archivo escribe "COMPAÑÍA"
/// en una hoja y "COMPAÑIA" en otra, y porque una tilde no debe impedir el proceso.
/// </summary>
public static class ExcelColumnMap
{
    /// <summary>
    /// Normaliza un encabezado para compararlo: sin tildes, en mayúsculas, con los espacios internos
    /// colapsados y sin espacios en los extremos.
    /// </summary>
    public static string Normalize(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return string.Empty;
        }

        string decomposed = header.Normalize(NormalizationForm.FormD);
        StringBuilder builder = new(decomposed.Length);

        foreach (char character in decomposed)
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(char.ToUpperInvariant(character));
        }

        string withoutAccents = builder.ToString().Normalize(NormalizationForm.FormC);
        return string.Join(' ', withoutAccents.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Resuelve los encabezados requeridos contra los que trae la hoja. Devuelve, por cada requerido,
    /// el texto exacto del encabezado encontrado, o el motivo cuando falta.
    /// </summary>
    public static ExcelColumnResolution Resolve(
        IReadOnlyList<string> headers,
        IReadOnlyList<string> required)
    {
        Dictionary<string, string> found = new(StringComparer.Ordinal);
        List<string> missing = [];

        foreach (string header in headers)
        {
            string normalized = Normalize(header);
            if (normalized.Length == 0 || found.ContainsKey(normalized))
            {
                continue;
            }

            found[normalized] = header;
        }

        Dictionary<string, string> resolved = new(StringComparer.Ordinal);

        foreach (string wanted in required)
        {
            string normalized = Normalize(wanted);
            if (found.TryGetValue(normalized, out string? actual))
            {
                resolved[wanted] = actual;
            }
            else
            {
                missing.Add(wanted);
            }
        }

        return new ExcelColumnResolution(resolved, missing);
    }
}

/// <summary>Resultado de resolver las columnas requeridas de una hoja.</summary>
/// <param name="Resolved">Encabezado requerido contra el texto exacto que trae la hoja.</param>
/// <param name="Missing">Encabezados requeridos que la hoja no tiene.</param>
public sealed record ExcelColumnResolution(
    IReadOnlyDictionary<string, string> Resolved,
    IReadOnlyList<string> Missing)
{
    /// <summary>Indica si la hoja tiene todas las columnas requeridas.</summary>
    public bool IsComplete => Missing.Count == 0;
}
