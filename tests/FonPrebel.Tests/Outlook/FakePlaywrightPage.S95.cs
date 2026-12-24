using FonPrebel.Infrastructure.Outlook;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S95/T43: ampliaciones del doble de página para el re-render que borra campos, el adjunto cargando o
/// presente sólo en un nodo oculto, el modal «Please wait to send» y el compositor abierto entre destinatarios.
/// </summary>
public sealed partial class FakeOutlookPageState
{
    private readonly Dictionary<string, string[]> _revealedOnClick = new(StringComparer.Ordinal);

    public string? FocusedField { get; private set; }

    public bool AttachmentLoading { get; set; }

    public int AttachmentLoadingPolls { get; set; }

    public int AttachmentReadyChecks { get; private set; }

    public string? HiddenAttachmentName { get; set; }

    public Action<string>? OnFieldRead { get; set; }

    public Action? OnAttachmentReady { get; set; }

    public void RevealOnClick(string trigger, params string[] selectors) =>
        _revealedOnClick[trigger] = selectors;

    public void ApplyClickReveal(string selector)
    {
        if (!_revealedOnClick.TryGetValue(selector, out string[]? selectors))
        {
            return;
        }

        foreach (string item in selectors)
        {
            VisibleSelectors.Add(item);
        }
    }

    public void MarkFocused(string selector) => FocusedField = selector;

    public void ApplyPressEffect(string selector, string key)
    {
        MarkFocused(selector);

        if (key == "Enter" && OutlookComposerSelectors.BodyFields.Contains(selector))
        {
            FieldTexts[selector] = (FieldTexts.TryGetValue(selector, out string? current) ? current : string.Empty) + "\n";
        }
    }

    public void AppendInsertedText(string text)
    {
        if (FocusedField is not null && OutlookComposerSelectors.BodyFields.Contains(FocusedField))
        {
            FieldTexts[FocusedField] =
                (FieldTexts.TryGetValue(FocusedField, out string? current) ? current : string.Empty) + text;
        }
    }

    public bool IsAttachmentReady(string fileName)
    {
        AttachmentReadyChecks++;

        if (!IsAttachmentVisible(fileName))
        {
            return false;
        }

        if (AttachmentLoadingPolls > 0)
        {
            AttachmentLoadingPolls--;
            return false;
        }

        if (AttachmentLoading)
        {
            return false;
        }

        OnAttachmentReady?.Invoke();
        return true;
    }

    public bool EvaluateBoolScript(string expression, string target)
    {
        // S175 (spec 0.68): el atajo del host pregunta por el estado de carga de la página.
        if (expression.Contains("readyState", StringComparison.Ordinal))
        {
            return ReadyStateComplete;
        }

        if (expression.Contains("s110-send-blocked", StringComparison.OrdinalIgnoreCase))
        {
            return SendBlockedByOverlay;
        }

        if (expression.Contains("attachment-ready", StringComparison.OrdinalIgnoreCase))
        {
            return IsAttachmentReady(target);
        }

        if (expression.Contains("attachment", StringComparison.OrdinalIgnoreCase))
        {
            return IsAttachmentVisible(target);
        }

        if (expression.Contains("recipient-chip", StringComparison.OrdinalIgnoreCase))
        {
            return HasVisibleRecipientChip(target);
        }

        if (expression.Contains("recipient-suggestion-exact", StringComparison.OrdinalIgnoreCase))
        {
            return HasExactRecipientSuggestion(target);
        }

        if (expression.Contains("recipient-suggestions-visible", StringComparison.OrdinalIgnoreCase))
        {
            return HasVisibleSuggestions();
        }

        return expression.Contains("recipient", StringComparison.OrdinalIgnoreCase)
            && ConfirmedRecipients.Contains(target);
    }
}
