using System.Text.RegularExpressions;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// §2.29 y §2.30 r15 (spec 0.33, S75): diagnóstico <b>opcional</b> que un navegador puede exponer para que la
/// bitácora diga qué pantalla se vio cuando no se reconoce o el ingreso falla. Es opcional para que los dobles
/// de las pruebas y cualquier otro navegador sigan funcionando sin implementarlo.
/// </summary>
public interface IOutlookScreenDiagnostics
{
    /// <summary>Última pantalla inspeccionada: estado reconocido, título y dirección sin consulta.</summary>
    OutlookScreenSnapshot? LastScreen { get; }
}

/// <summary>
/// §2.29 r3 y §2.30 r15: descripción corta de una pantalla de Outlook para la bitácora. Nunca lleva el contenido
/// del correo, ni la contraseña, ni parámetros de consulta (que en Microsoft pueden traer códigos y tokens).
/// </summary>
public sealed record OutlookScreenSnapshot
{
    /// <summary>Título de reserva cuando la página no tiene uno legible.</summary>
    public const string EmptyTitle = "(sin título)";

    /// <summary>Dirección de reserva cuando la página no tiene una legible.</summary>
    public const string EmptyUrl = "(sin dirección)";

    /// <summary>Largo máximo del título que se registra, para que la línea de la bitácora siga siendo corta.</summary>
    public const int MaxTitleLength = 120;

    private const int MaxUrlLength = 200;

    private OutlookScreenSnapshot(OutlookBrowserGate gate, string title, string url)
    {
        Gate = gate;
        Title = title;
        Url = url;
    }

    /// <summary>Estado reconocido de la pantalla.</summary>
    public OutlookBrowserGate Gate { get; }

    /// <summary>Título de la página, con los espacios colapsados y sin pasar del largo máximo.</summary>
    public string Title { get; }

    /// <summary>Dirección sin esquema, sin usuario, sin consulta y sin fragmento.</summary>
    public string Url { get; }

    /// <summary>Nombre legible del estado para la línea en español de la bitácora.</summary>
    public string StateLabel => Gate switch
    {
        OutlookBrowserGate.SessionActive => "sesión activa",
        OutlookBrowserGate.LoginRequired => "ingreso",
        OutlookBrowserGate.TwoFactorRequired => "verificación en dos pasos",
        _ => "desconocida",
    };

    /// <summary>Arma la descripción saneando el título y la dirección antes de guardarlos.</summary>
    public static OutlookScreenSnapshot Create(OutlookBrowserGate gate, string? title, string? url) =>
        new(gate, CleanTitle(title), SanitizeUrl(url));

    /// <summary>
    /// Deja la dirección en lo que identifica la pantalla: host y ruta. Quita esquema, usuario, consulta y
    /// fragmento, porque la consulta de Microsoft puede llevar códigos o tokens que no van a la bitácora.
    /// </summary>
    public static string SanitizeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return EmptyUrl;
        }

        string trimmed = url.Trim();
        int cut = trimmed.IndexOfAny(['?', '#']);

        if (cut >= 0)
        {
            trimmed = trimmed[..cut];
        }

        string described = Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                ? uri.Authority + uri.AbsolutePath
                : trimmed;

        if (described.Length == 0)
        {
            return EmptyUrl;
        }

        return described.Length <= MaxUrlLength ? described : described[..MaxUrlLength] + "…";
    }

    /// <summary>Junta los espacios de más y recorta el título para que la línea siga siendo legible.</summary>
    public static string CleanTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return EmptyTitle;
        }

        string collapsed = Regex.Replace(title.Trim(), @"\s+", " ");

        return collapsed.Length <= MaxTitleLength
            ? collapsed
            : collapsed[..(MaxTitleLength - 1)] + "…";
    }
}
