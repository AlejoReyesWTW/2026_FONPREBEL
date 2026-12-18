using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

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

    private static readonly Regex FieldWhitespace = new(@"\s+", RegexOptions.Compiled);

    public string? VisibleRecipientChipEmail { get; set; }

    /// <summary>S108/T56: coordenadas de un campo duplicado (textos por índice) y qué índice está oculto.</summary>
    public Dictionary<string, List<string>> IndexedFieldTexts { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, HashSet<int>> HiddenIndexes { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, int> SelectorCounts { get; } = new(StringComparer.Ordinal);

    /// <summary>S108/T56: rutas que entraron por el FileChooser nativo que dispara el menú del clip.</summary>
    public List<string> FileChooserPaths { get; } = [];

    /// <summary>S127/T72: el menú del clip se abre y se pulsa, pero el selector nativo nunca llega.</summary>
    public bool FileChooserTimesOut { get; set; }

    /// <summary>S108/T56: el PDF llega por el FileChooser nativo que dispara la opción del menú del clip.</summary>
    public void SetFilesFromChooser(string path)
    {
        Actions.Add("filechooser:" + path);
        FileChooserPaths.Add(path);

        if (AttachmentAppearsOnSetFiles)
        {
            VisibleAttachmentName = Path.GetFileName(path);
        }

        OnSetFiles?.Invoke(path);
    }

    /// <summary>S108/T56: campo con varias coincidencias en el DOM; sólo una queda visible.</summary>
    public void SetupDuplicatedField(string selector, int visibleIndex, params string[] values)
    {
        SelectorCounts[selector] = values.Length;
        IndexedFieldTexts[selector] = [.. values];
        HiddenIndexes[selector] = [.. Enumerable.Range(0, values.Length).Where(index => index != visibleIndex)];
    }

    /// <summary>S108/T56: control con varias coincidencias en el DOM; sólo una queda visible.</summary>
    public void SetupMultipleMatches(string selector, int total, int visibleIndex)
    {
        SelectorCounts[selector] = total;
        HiddenIndexes[selector] = [.. Enumerable.Range(0, total).Where(index => index != visibleIndex)];
    }

    /// <summary>S108/T56: visibilidad por coincidencia, como el DOM real con nodos ocultos antes del visible.</summary>
    public bool IsVisibleAt(string selector, int index)
    {
        // S110/T58: un selector con alcance a un diálogo sólo está visible si el diálogo lo está.
        if (TryGetScopedInner(selector, out string inner, out string scope))
        {
            return IsVisibleAt(scope, 0) && IsVisibleAt(inner, index);
        }

        if (HiddenIndexes.TryGetValue(selector, out HashSet<int>? hidden) && hidden.Contains(index))
        {
            return false;
        }

        if (SelectorCounts.TryGetValue(selector, out int total))
        {
            return index >= 0 && index < total && (VisibleSelectors.Contains(selector) || IsSelectorVisible(selector));
        }

        return index == 0 && IsSelectorVisible(selector);
    }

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

    public string ResolveFieldText(string? selector, string expression, int index = 0)
    {
        if (expression.Contains("recipient-value", StringComparison.OrdinalIgnoreCase))
        {
            return ReadFieldText(selector, index);
        }

        if (index == 0 && selector is not null && ContainerTexts.TryGetValue(selector, out string? container))
        {
            return container;
        }

        // El script de texto del campo (FieldTextScript) colapsa espacios y recorta como el DOM real.
        return FieldWhitespace.Replace(ReadFieldText(selector, index), " ").Trim();
    }

    private string ReadFieldText(string? selector, int index)
    {
        if (selector is null)
        {
            return string.Empty;
        }

        if (IndexedFieldTexts.TryGetValue(selector, out List<string>? values)
            && index >= 0
            && index < values.Count)
        {
            return values[index];
        }

        return FieldTexts.TryGetValue(selector, out string? current) ? current : string.Empty;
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

/// <summary>S108/T56: selector nativo de archivos que Playwright entrega cuando la opción del menú lo dispara.</summary>
public class FakeFileChooserProxy : DispatchProxy
{
    public FakeOutlookPageState State { get; set; } = new();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        switch (targetMethod!.Name)
        {
            case "SetFilesAsync":
                State.SetFilesFromChooser(args![0]?.ToString() ?? string.Empty);
                return Task.CompletedTask;
            default:
                throw new NotSupportedException($"IFileChooser.{targetMethod.Name}");
        }
    }
}

internal static class FakeFileChooser
{
    /// <summary>S127/T72: un solo nombre público para la operación de esperar el selector nativo.</summary>
    public static async Task<IFileChooser> AwaitChooser(FakeOutlookPageState state, Func<Task> action)
    {
        await action().ConfigureAwait(false);

        if (state.FileChooserTimesOut)
        {
            throw new TimeoutException("selector nativo simulado ausente");
        }

        IFileChooser chooser = DispatchProxy.Create<IFileChooser, FakeFileChooserProxy>();
        ((FakeFileChooserProxy)(object)chooser).State = state;

        return chooser;
    }
}
