using System.Text.RegularExpressions;

namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S93/T41: elige el control de archivos correcto del compositor de Outlook web. El primer
/// <c>input[type="file"]</c> suele ser el de imágenes insertadas en el editor (<c>accept="image/*"</c>), que
/// rechaza un PDF; se prefiere el que admite <c>.pdf</c>/<c>application/pdf</c> y, si no hay, uno sin restricción.
/// </summary>
internal static class OutlookAttachmentInput
{
    /// <summary>Índice del control adecuado; -1 si todos están restringidos a algo que no admite PDF.</summary>
    public static int SelectFileInput(IReadOnlyList<string?> accepts)
    {
        int unrestricted = -1;

        for (int index = 0; index < accepts.Count; index++)
        {
            string accept = (accepts[index] ?? string.Empty).Trim().ToLowerInvariant();

            if (accept.Length == 0 || accept.Contains("*/*", StringComparison.Ordinal))
            {
                if (unrestricted < 0)
                {
                    unrestricted = index;
                }

                continue;
            }

            if (accept.Contains("application/pdf", StringComparison.Ordinal)
                || accept.Contains(".pdf", StringComparison.Ordinal))
            {
                return index;
            }
        }

        return unrestricted;
    }
}

/// <summary>
/// S109/T57: motivos estables del envío que no viven en <c>EmailSendText</c> porque nacen del DOM del
/// compositor; son textos claros para la pantalla, la base y la bitácora, sin datos del correo.
/// </summary>
internal static class OutlookSendReasons
{
    /// <summary>El botón «Enviar» estaba visible y habilitado, pero el clic no se pudo completar.</summary>
    internal const string SendClickFailureReason = "No se pudo pulsar el botón «Enviar» de Outlook.";
}

/// <summary>S93/T41: separa el cuerpo del correo en párrafos para insertarlos uno por uno en Outlook web.</summary>
internal static class OutlookEmailBody
{
    /// <summary>Párrafos no vacíos del cuerpo, respetando saltos de línea simples o dobles.</summary>
    public static string[] SplitParagraphs(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return [];
        }

        string normalized = body.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        return [.. Regex.Split(normalized, @"\n+")
            .Select(paragraph => paragraph.Trim())
            .Where(paragraph => paragraph.Length > 0)];
    }
}
