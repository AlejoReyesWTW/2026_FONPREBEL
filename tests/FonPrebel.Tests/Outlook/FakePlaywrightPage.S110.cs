namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S110/T58: ampliaciones del doble de página para los diálogos modales del compositor (con su fondo
/// <c>DialogSurface__backdrop</c>), los selectores con alcance a un diálogo —<c>[role="dialog"] button…</c>— y
/// los atributos/texto seguros con los que se filtra el botón «New email» de los candidatos de Enviar.
/// </summary>
public sealed partial class FakeOutlookPageState
{
    private static readonly string[] DialogScopePrefixes =
    [
        "[role=\"dialog\"]",
        "[role=\"alertdialog\"]",
    ];

    /// <summary>Evidencia S108: el botón primario partido real trae <c>aria-label="Send"</c>.</summary>
    private static readonly string[] HeuristicSendSelectors =
    [
        "button[id$=\"__primaryActionButton\"]",
        "button[class*=\"fui-SplitButton__primaryActionButton\"]",
        "button[class*=\"SplitButton__primaryActionButton\"]",
    ];

    /// <summary>Atributos declarados del DOM simulado (aria-label, title…) por selector.</summary>
    public Dictionary<string, Dictionary<string, string>> ElementAttributes { get; } = new(StringComparer.Ordinal);

    /// <summary>Texto visible declarado del DOM simulado por selector.</summary>
    public Dictionary<string, string> ElementTexts { get; } = new(StringComparer.Ordinal);

    /// <summary>Hit-test simulado: el centro de Enviar recibe el fondo modal de un diálogo.</summary>
    public bool SendBlockedByOverlay { get; set; }

    public void SetElementAttribute(string selector, string attribute, string value)
    {
        if (!ElementAttributes.TryGetValue(selector, out Dictionary<string, string>? attributes))
        {
            attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            ElementAttributes[selector] = attributes;
        }

        attributes[attribute] = value;
    }

    /// <summary>Atributos del DOM simulado: los declarados y el aria-label real del botón partido.</summary>
    public string? ResolveAttribute(string selector, string attribute)
    {
        if (ElementAttributes.TryGetValue(selector, out Dictionary<string, string>? attributes)
            && attributes.TryGetValue(attribute, out string? value))
        {
            return value;
        }

        if (HeuristicSendSelectors.Contains(selector, StringComparer.Ordinal)
            && string.Equals(attribute, "aria-label", StringComparison.OrdinalIgnoreCase))
        {
            return "Send";
        }

        return null;
    }

    public string? ResolveTextContent(string selector) =>
        ElementTexts.TryGetValue(selector, out string? text) ? text : null;

    /// <summary>Separa un selector con alcance a un diálogo (<c>[role="dialog"] button…</c>).</summary>
    public bool TryGetScopedInner(string selector, out string inner, out string scope)
    {
        foreach (string prefix in DialogScopePrefixes)
        {
            if (selector.Length > prefix.Length + 1
                && selector.StartsWith(prefix + " ", StringComparison.Ordinal))
            {
                scope = prefix;
                inner = selector[(prefix.Length + 1)..];

                return true;
            }
        }

        scope = string.Empty;
        inner = selector;

        return false;
    }

    /// <summary>El clic sobre un control con alcance recae sobre el control de dentro del diálogo.</summary>
    public string EffectiveSelector(string selector) =>
        TryGetScopedInner(selector, out string inner, out _) ? inner : selector;
}
