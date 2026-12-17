namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// S110/T58: los diálogos modales que dejan el compositor tapado, su botón de confirmación DENTRO del diálogo y
/// el filtro que saca «New email» de los candidatos de Enviar. Vive aparte de <c>OutlookComposerSelectors.cs</c>
/// para respetar el límite de líneas de S2.
/// </summary>
internal static partial class OutlookComposerSelectors
{
    // S110: diálogos modales del compositor. La evidencia real es «Discard message» («Are you sure you want to
    // discard this draft?») y el modal de espera «Please wait to send».
    internal static readonly string[] ComposerDialogMarkers =
    [
        "[role=\"dialog\"]",
        "[role=\"alertdialog\"]",
        "text=/Discard message/i",
        "text=/Are you sure you want to discard this draft/i",
        "text=/Please wait to send/i",
        "text=/Attachments are still loading/i",
        "text=/Espere para enviar/i",
        "text=/Espera para enviar/i",
    ];

    // S110: el fondo modal (`fui-DialogSurface__backdrop`) que tapa el Asunto y el botón Enviar.
    internal static readonly string[] ComposerDialogBackdrops =
    [
        "[class*=\"DialogSurface__backdrop\"]",
    ];

    // S110: confirmación con alcance al diálogo (`[role="dialog"] button…`); nunca un «OK» suelto de la página,
    // que puede ser otro botón o el OK oculto de otro diálogo.
    internal static readonly string[] DialogConfirmButtons =
    [
        "[role=\"dialog\"] button:text-is(\"OK\")",
        "[role=\"dialog\"] button:text-is(\"Ok\")",
        "[role=\"dialog\"] button:text-is(\"Aceptar\")",
        "[role=\"alertdialog\"] button:text-is(\"OK\")",
        "[role=\"alertdialog\"] button:text-is(\"Ok\")",
        "[role=\"alertdialog\"] button:text-is(\"Aceptar\")",
        "[role=\"dialog\"] [role=\"button\"]:text-is(\"OK\")",
        "[role=\"dialog\"] [role=\"button\"]:text-is(\"Aceptar\")",
        "[role=\"dialog\"] button:has-text(\"OK\")",
        "[role=\"dialog\"] button:has-text(\"Aceptar\")",
        "[role=\"dialog\"] button:has-text(\"Discard\")",
        "[role=\"dialog\"] button:has-text(\"Descartar\")",
        "[role=\"alertdialog\"] button:has-text(\"OK\")",
        "[role=\"alertdialog\"] button:has-text(\"Aceptar\")",
        "[role=\"dialog\"] [role=\"button\"]:has-text(\"OK\")",
        "[role=\"dialog\"] [role=\"button\"]:has-text(\"Aceptar\")",
        "[role=\"dialog\"] button[aria-label=\"OK\"]",
        "[role=\"dialog\"] button[aria-label=\"Aceptar\"]",
    ];

    // S110: los heurísticos por id/clase del botón partido también alcanzan «New email», que es un split button
    // igual que Enviar; sólo valen si el control además se llama Send/Enviar.
    internal static readonly string[] SendHeuristicSelectors =
    [
        "button[id$=\"__primaryActionButton\"]",
        "button[class*=\"fui-SplitButton__primaryActionButton\"]",
        "button[class*=\"SplitButton__primaryActionButton\"]",
    ];

    // S110: palabras de los botones de redactar que nunca son el botón Enviar.
    private static readonly string[] ExcludedSendWords =
    [
        "new email",
        "new message",
        "new mail",
        "nuevo correo",
        "nuevo mensaje",
        "redactar",
        "compose",
    ];

    internal static bool IsHeuristicSendSelector(string selector) =>
        SendHeuristicSelectors.Contains(selector, StringComparer.Ordinal);

    /// <summary>
    /// S110: dice si un control visible puede ser el botón «Enviar». Excluye «New email», «Nuevo correo»,
    /// «New message», «Redactar»… por aria-label, title o texto, y exige aria-label Send/Enviar o texto EXACTO
    /// Send/Enviar cuando el candidato sale de un selector heurístico por id o clase.
    /// </summary>
    internal static bool IsSendCandidateAllowed(string selector, string? ariaLabel, string? title, string? text)
    {
        string aria = Collapse(ariaLabel).ToLowerInvariant();
        string titleText = Collapse(title).ToLowerInvariant();
        string textValue = Collapse(text);

        if (ExcludedSendWords.Any(word =>
                aria.Contains(word, StringComparison.Ordinal)
                || titleText.Contains(word, StringComparison.Ordinal)
                || textValue.Contains(word, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (!IsHeuristicSendSelector(selector))
        {
            return true;
        }

        if (aria is "send" or "enviar")
        {
            return true;
        }

        return string.Equals(textValue, "Send", StringComparison.OrdinalIgnoreCase)
            || string.Equals(textValue, "Enviar", StringComparison.OrdinalIgnoreCase);
    }

    private static string Collapse(string? value) =>
        string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
