using System.Text.RegularExpressions;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// S96/T44: ampliaciones del doble de página para el chip real con su X, el campo vacío leído por
/// <c>value</c> aunque el contenedor tenga texto, la opción visible de sugerencias y el desplegable que
/// bloquea Asunto/cuerpo mientras siga abierto.
/// </summary>
public sealed partial class FakeOutlookPageState
{
    private static readonly Regex SuggestionTextSelector = new(
        ":has-text\\(\"((?:\\\\.|[^\"])*)\"\\)",
        RegexOptions.Compiled);

    public string? VisibleRecipientChipEmail { get; set; }

    public List<string> SuggestionOptions { get; } = [];

    public bool SuggestionDropdownOpen { get; set; }

    public Dictionary<string, string> ContainerTexts { get; } = new(StringComparer.Ordinal);

    public void ShowRecipientChip(string email) => VisibleRecipientChipEmail = email;

    public bool IsSelectorVisible(string selector)
    {
        if (VisibleSelectors.Contains(selector))
        {
            return true;
        }

        return TrySuggestionSelectorEmail(selector, out string? email)
            && !string.IsNullOrWhiteSpace(email)
            && SuggestionOptions.Any(option => ContainsExactEmail(option, email));
    }

    public string ResolveFieldText(string? selector, string expression)
    {
        if (expression.Contains("recipient-value", StringComparison.OrdinalIgnoreCase))
        {
            return selector is not null && FieldTexts.TryGetValue(selector, out string? value)
                ? value
                : string.Empty;
        }

        if (selector is not null && ContainerTexts.TryGetValue(selector, out string? container))
        {
            return container;
        }

        return selector is not null && FieldTexts.TryGetValue(selector, out string? current)
            ? current
            : string.Empty;
    }

    public bool HasVisibleRecipientChip(string email)
    {
        if (ConfirmedRecipients.Contains(email))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(VisibleRecipientChipEmail)
            && string.Equals(VisibleRecipientChipEmail, email, StringComparison.OrdinalIgnoreCase);
    }

    public bool HasExactRecipientSuggestion(string email) =>
        SuggestionOptions.Any(option => ContainsExactEmail(option, email));

    public bool HasVisibleSuggestions() =>
        SuggestionDropdownOpen
        || SuggestionOptions.Count > 0
        || VisibleSelectors.Any(selector =>
            selector.Contains("Suggested contacts", StringComparison.OrdinalIgnoreCase)
            || selector.Contains("Contactos sugeridos", StringComparison.OrdinalIgnoreCase));

    private static bool TrySuggestionSelectorEmail(string selector, out string? email)
    {
        Match match = SuggestionTextSelector.Match(selector);
        email = match.Success ? match.Groups[1].Value.Replace("\\\"", "\"", StringComparison.Ordinal) : null;

        return match.Success;
    }

    private static bool ContainsExactEmail(string text, string email)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        int start = 0;

        while ((start = text.IndexOf(email, start, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            bool beforeOk = start == 0 || !IsEmailChar(text[start - 1]);
            int end = start + email.Length;
            bool afterOk = end >= text.Length || !IsEmailChar(text[end]);

            if (beforeOk && afterOk)
            {
                return true;
            }

            start++;
        }

        return false;
    }

    private static bool IsEmailChar(char character) =>
        char.IsLetterOrDigit(character) || character is '.' or '_' or '%' or '+' or '-' or '@';
}
