using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FonPrebel.Application.Services;

/// <summary>
/// S111 (§3 Fase 3): nombre de archivo del PDF de un jubilado, tomado de su nombre completo y saneado para
/// Windows, con el contador <c> (2)</c>, <c> (3)</c>… cuando ese nombre ya existe en la carpeta.
/// </summary>
/// <remarks>
/// La contraseña del PDF no depende de esta clase: sigue siendo la cédula (<c>PdfReportBuilder.Protect</c>).
/// Acá sólo se decide cómo se llama el archivo para que Windows lo acepte y dos personas con el mismo nombre
/// no se pisen.
/// </remarks>
public static class PdfFileName
{
    /// <summary>Extensión de los documentos de la fase 3.</summary>
    public const string Extension = ".pdf";

    /// <summary>Largo máximo del nombre, contando la extensión.</summary>
    public const int MaxLength = 100;

    private static readonly char[] InvalidChars = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>
    /// Nombre base saneado, sin extensión y recortado para que la extensión quepa en
    /// <see cref="MaxLength"/> caracteres. Si el nombre no deja nada útil, usa la cédula.
    /// </summary>
    public static string BaseName(string? fullName, string cedula)
    {
        string raw = string.IsNullOrWhiteSpace(fullName) ? cedula : fullName!;
        string sanitized = Sanitize(raw);

        if (sanitized.Length == 0)
        {
            sanitized = Sanitize(cedula);
        }

        return Fit(sanitized, suffixLength: 0);
    }

    /// <summary>Nombre de archivo final del jubilado, con la extensión.</summary>
    public static string FileName(string? fullName, string cedula) => BaseName(fullName, cedula) + Extension;

    /// <summary>Ruta libre dentro de la carpeta, con <c> (2)</c>, <c> (3)</c>… si el nombre ya existe.</summary>
    public static string UniquePath(string folder, string? fullName, string cedula)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        string baseName = BaseName(fullName, cedula);
        int counter = 1;

        while (true)
        {
            string suffix = counter == 1 ? string.Empty : $" ({counter})";
            string name = Fit(baseName, suffix.Length) + suffix + Extension;
            string candidate = Path.Combine(folder, name);

            if (!File.Exists(candidate))
            {
                return candidate;
            }

            counter++;
        }
    }

    /// <summary>Reemplaza lo que Windows no admite, colapsa espacios y quita espacios y punto finales.</summary>
    private static string Sanitize(string text)
    {
        StringBuilder builder = new(text.Length);

        foreach (char character in text)
        {
            builder.Append(IsInvalid(character) ? '_' : character);
        }

        string collapsed = Regex.Replace(builder.ToString(), " {2,}", " ");

        return TrimEnds(collapsed);
    }

    private static bool IsInvalid(char character) =>
        char.IsControl(character) || Array.IndexOf(InvalidChars, character) >= 0;

    private static string TrimEnds(string value) => value.Trim().TrimEnd(' ', '.');

    /// <summary>Recorta el nombre base al largo disponible, sin dejar espacios ni puntos al final.</summary>
    private static string Fit(string value, int suffixLength)
    {
        int available = MaxLength - Extension.Length - suffixLength;
        string trimmed = value.Length > available ? value[..available] : value;

        trimmed = TrimEnds(trimmed);

        return trimmed.Length == 0 ? "_" : trimmed;
    }
}
