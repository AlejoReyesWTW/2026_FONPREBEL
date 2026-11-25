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
    ///
    /// No usa <c>Normalize(FormD)</c>: eso depende de ICU, y en un proceso con globalización invariante
    /// —o en un entorno sin esas tablas— la descomposición no ocurre y la tilde queda. Acá el mapeo es
    /// explícito y determinista: los acentos se doblan a su letra y los signos diacríticos sueltos se
    /// descartan, de modo que sirve tanto para texto precompuesto como descompuesto.
    /// </summary>
    public static string Normalize(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return string.Empty;
        }

        StringBuilder builder = new(header.Length);
        bool pendingSpace = false;

        foreach (char raw in header)
        {
            if (IsDiacritic(raw))
            {
                continue;
            }

            if (char.IsWhiteSpace(raw))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(Fold(char.ToUpperInvariant(raw)));
        }

        return builder.ToString();
    }

    private static bool IsDiacritic(char character) => character is >= '\u0300' and <= '\u036F';

    private static char Fold(char character) => character switch
    {
        'Á' or 'À' or 'Ä' or 'Â' or 'Ã' or 'Å' or 'á' or 'à' or 'ä' or 'â' or 'ã' or 'å' => 'A',
        'É' or 'È' or 'Ë' or 'Ê' or 'é' or 'è' or 'ë' or 'ê' => 'E',
        'Í' or 'Ì' or 'Ï' or 'Î' or 'í' or 'ì' or 'ï' or 'î' => 'I',
        'Ó' or 'Ò' or 'Ö' or 'Ô' or 'Õ' or 'ó' or 'ò' or 'ö' or 'ô' or 'õ' => 'O',
        'Ú' or 'Ù' or 'Ü' or 'Û' or 'ú' or 'ù' or 'ü' or 'û' => 'U',
        'Ñ' or 'ñ' => 'N',
        'Ç' or 'ç' => 'C',
        _ => character,
    };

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
