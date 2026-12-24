using System.IO;
using System.Reflection;
using System.Text.Json;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// IPage/ILocator/IKeyboard falsos para probar el envío real de <c>PlaywrightOutlookBrowser</c> sin abrir Edge.
/// La página simulada expone qué selectores están visibles, registra lo que el navegador hace sobre ella y
/// permite cambiar el DOM desde callbacks (abrir o cerrar el compositor).
/// </summary>
public sealed partial class FakeOutlookPageState
{
    public string Url { get; set; } = "https://outlook.office.com/mail/";

    /// <summary>
    /// S175 (spec 0.68): la página de mentira responde «complete» a <c>document.readyState</c>, como una
    /// página que terminó de cargar; la prueba lo pone en falso cuando quiere una página que sigue cargando.
    /// </summary>
    public bool ReadyStateComplete { get; set; } = true;

    public string Title { get; set; } = "Outlook";

    public string[] Labels { get; set; } = [];

    public HashSet<string> VisibleSelectors { get; } = new(StringComparer.Ordinal);

    public HashSet<string> DisabledSelectors { get; } = new(StringComparer.Ordinal);

    public List<string> Actions { get; } = [];

    public List<string> FilledValues { get; } = [];

    public List<string> TypedValues { get; } = [];

    public List<string> InsertedTexts { get; } = [];

    public List<string> DocumentKeys { get; } = [];

    public Dictionary<string, string> FieldTexts { get; } = new(StringComparer.Ordinal);

    public HashSet<string> TypedFields { get; } = new(StringComparer.Ordinal);

    public HashSet<string> ConfirmedRecipients { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string?> FileInputAccepts { get; } = [];

    public List<(int Index, string Selector, string Path)> FileSets { get; } = [];

    public int FileInputs { get; set; } = 1;

    public int FileInputCount => FileInputAccepts.Count > 0 ? FileInputAccepts.Count : FileInputs;

    public bool AttachmentAppearsOnSetFiles { get; set; } = true;

    public bool ConfirmEmailOnEnter { get; set; } = true;

    public bool? ConfirmEmailOnTab { get; set; }

    public int EnabledChecks { get; private set; }

    public Action<string>? OnEnabledCheck { get; set; }

    public string? VisibleAttachmentName { get; set; }

    public Action<string>? OnClick { get; set; }

    public Action<string, string>? OnFill { get; set; }

    public Action<string, string>? OnPress { get; set; }

    public Action<string>? OnType { get; set; }

    public Action<string>? OnDocumentKey { get; set; }

    public Action<string>? OnSetFiles { get; set; }

    public Action<string>? OnGoto { get; set; }

    public bool IsVisible(string selector) => IsVisibleAt(selector, 0);

    public int Count(string selector)
    {
        if (TryGetScopedInner(selector, out string inner, out string scope))
        {
            return IsVisibleAt(scope, 0) ? Count(inner) : 0;
        }

        if (selector == OutlookComposerSelectors.FileInputSelector)
        {
            return FileInputCount;
        }

        if (SelectorCounts.TryGetValue(selector, out int total))
        {
            return VisibleSelectors.Contains(selector) || IsSelectorVisible(selector) ? total : 0;
        }

        return IsVisibleAt(selector, 0) ? 1 : 0;
    }

    public string? GetAttribute(string selector, int index, string attribute)
    {
        if (selector == OutlookComposerSelectors.FileInputSelector
            && string.Equals(attribute, "accept", StringComparison.OrdinalIgnoreCase))
        {
            return index >= 0 && index < FileInputAccepts.Count ? FileInputAccepts[index] : null;
        }

        return ResolveAttribute(selector, attribute);
    }

    public bool IsAttachmentVisible(string fileName) =>
        !string.IsNullOrWhiteSpace(fileName)
        && string.Equals(VisibleAttachmentName, fileName, StringComparison.OrdinalIgnoreCase);

    public void Click(string selector)
    {
        // S110/T58: un clic con alcance a un diálogo cae sobre el control de dentro del diálogo.
        string effective = EffectiveSelector(selector);
        Actions.Add("click:" + effective);
        ApplyClickReveal(effective);
        MarkFocused(effective);
        OnClick?.Invoke(effective);
    }

    public void Fill(string selector, string value, int index = 0)
    {
        Actions.Add("fill:" + selector);
        FilledValues.Add(value);

        if (IndexedFieldTexts.TryGetValue(selector, out List<string>? values)
            && index >= 0
            && index < values.Count)
        {
            values[index] = value;
        }

        FieldTexts[selector] = value;
        MarkFocused(selector);
        OnFill?.Invoke(selector, value);
    }

    public void TypeSequentially(string selector, string value)
    {
        Actions.Add("type:" + selector + ":" + value);
        TypedValues.Add(value);

        FieldTexts[selector] = (FieldTexts.TryGetValue(selector, out string? current) ? current : string.Empty) + value;
        TypedFields.Add(selector);
        MarkFocused(selector);
        OnType?.Invoke(selector);
    }

    public void ProbeEnabled(string selector)
    {
        EnabledChecks++;
        OnEnabledCheck?.Invoke(selector);
    }

    public void Press(string selector, string key)
    {
        Actions.Add("press:" + selector + ":" + key);
        ApplyPressEffect(selector, key);

        if (key is "Backspace" or "Delete")
        {
            FieldTexts[selector] = string.Empty;
            TypedFields.Remove(selector);
        }

        bool confirmsKey = key == "Enter"
            ? ConfirmEmailOnEnter
            : key == "Tab" && (ConfirmEmailOnTab ?? ConfirmEmailOnEnter);

        if (confirmsKey
            && TypedFields.Contains(selector)
            && FieldTexts.TryGetValue(selector, out string? current)
            && current.Contains('@', StringComparison.Ordinal))
        {
            ConfirmedRecipients.Add(current.Trim());
            FieldTexts[selector] = string.Empty;
            TypedFields.Remove(selector);
        }

        OnPress?.Invoke(selector, key);
    }

    public void InsertText(string text)
    {
        Actions.Add("insert:" + text);
        AppendInsertedText(text);
        InsertedTexts.Add(text);
    }

    public void PressDocument(string key)
    {
        DocumentKeys.Add(key);
        OnDocumentKey?.Invoke(key);
    }

    public void SetFiles(string selector, string path, int index)
    {
        Actions.Add($"file:{selector}[{index}]:{path}");
        FileSets.Add((index, selector, path));

        if (AttachmentAppearsOnSetFiles)
        {
            VisibleAttachmentName = Path.GetFileName(path);
        }

        OnSetFiles?.Invoke(path);
    }

    public void Goto(string url)
    {
        Actions.Add("goto:" + url);
        OnGoto?.Invoke(url);
    }
}

internal static class FakePlaywrightPage
{
    public static IPage Create(FakeOutlookPageState state)
    {
        IPage page = DispatchProxy.Create<IPage, FakePageProxy>();
        ((FakePageProxy)(object)page).State = state;

        return page;
    }
}

public class FakePageProxy : DispatchProxy
{
    public FakeOutlookPageState State { get; set; } = new();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        string name = targetMethod!.Name;

        return name switch
        {
            "get_Url" => State.Url,
            // S175: el descarte de la sesión lee el contexto de la página de mentira (limpia sus cookies).
            "get_Context" => FakeContextProxy.From(State),
            "get_Keyboard" => FakeLocatorFactory.Keyboard(State),
            "TitleAsync" => Task.FromResult(State.Title),
            "GotoAsync" => Goto((string)args![0]!),
            "RunAndWaitForFileChooserAsync" => FakeFileChooser.AwaitChooser(State, (Func<Task>)args![0]!),
            "Locator" => FakeLocatorFactory.Locator(State, (string)args![0]!),
            "EvaluateAsync" => FakeLocatorFactory.Evaluate(targetMethod, State, args, selector: null),
            _ => throw new NotSupportedException($"IPage.{name}"),
        };
    }

    private object Goto(string url)
    {
        State.Goto(url);
        return Task.FromResult<IResponse?>(null);
    }
}

public class FakeContextProxy : DispatchProxy
{
    public FakeOutlookPageState State { get; set; } = new();

    public static IBrowserContext From(FakeOutlookPageState state)
    {
        IBrowserContext context = DispatchProxy.Create<IBrowserContext, FakeContextProxy>();
        ((FakeContextProxy)(object)context).State = state;

        return context;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        return targetMethod!.Name switch
        {
            "ClearCookiesAsync" => Task.CompletedTask,
            _ => throw new NotSupportedException($"IContext.{targetMethod.Name}"),
        };
    }
}

public class FakeLocatorProxy : DispatchProxy
{
    public FakeOutlookPageState State { get; set; } = new();

    public string Selector { get; set; } = string.Empty;

    public int Index { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        string name = targetMethod!.Name;

        switch (name)
        {
            case "get_First":
                return FakeLocatorFactory.Locator(State, Selector, 0);
            case "Nth":
                return FakeLocatorFactory.Locator(State, Selector, (int)args![0]!);
            case "IsVisibleAsync":
                return Task.FromResult(State.IsVisibleAt(Selector, Index));
            case "IsEnabledAsync":
                State.ProbeEnabled(Selector);
                return Task.FromResult(!State.DisabledSelectors.Contains(Selector));
            case "FillAsync":
                State.Fill(Selector, (string)args![0]!, Index);
                return Task.CompletedTask;
            case "PressSequentiallyAsync":
                State.TypeSequentially(Selector, (string)args![0]!);
                return Task.CompletedTask;
            case "ClickAsync":
                if (State.ClickFailsFor.Contains(Selector))
                {
                    State.Actions.Add("clickfail:" + Selector);
                    State.OnClickFailure?.Invoke(Selector);
                    return Task.FromException(new TimeoutException("clic simulado fallido"));
                }

                State.Click(Selector);
                return Task.CompletedTask;
            case "PressAsync":
                State.Press(Selector, (string)args![0]!);
                return Task.CompletedTask;
            case "SetInputFilesAsync":
                State.SetFiles(Selector, args![0]?.ToString() ?? string.Empty, Index);
                return Task.CompletedTask;
            case "CountAsync":
                return Task.FromResult(State.Count(Selector));
            case "GetAttributeAsync":
                return Task.FromResult(State.GetAttribute(Selector, Index, (string)args![0]!));
            case "TextContentAsync":
                return Task.FromResult<string?>(State.ResolveTextContent(State.EffectiveSelector(Selector)));
            case "EvaluateAsync":
                return FakeLocatorFactory.Evaluate(targetMethod, State, args, Selector, Index);
            default:
                throw new NotSupportedException($"ILocator.{name}");
        }
    }
}

public class FakeKeyboardProxy : DispatchProxy
{
    public FakeOutlookPageState State { get; set; } = new();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        switch (targetMethod!.Name)
        {
            case "PressAsync":
                State.PressDocument((string)args![0]!);
                return Task.CompletedTask;
            case "InsertTextAsync":
                State.InsertText((string)args![0]!);
                return Task.CompletedTask;
            default:
                throw new NotSupportedException($"IKeyboard.{targetMethod.Name}");
        }
    }
}

internal static class FakeLocatorFactory
{
    public static ILocator Locator(FakeOutlookPageState state, string selector, int index = 0)
    {
        ILocator locator = DispatchProxy.Create<ILocator, FakeLocatorProxy>();
        FakeLocatorProxy proxy = (FakeLocatorProxy)(object)locator;
        proxy.State = state;
        proxy.Selector = selector;
        proxy.Index = index;

        return locator;
    }

    public static IKeyboard Keyboard(FakeOutlookPageState state)
    {
        IKeyboard keyboard = DispatchProxy.Create<IKeyboard, FakeKeyboardProxy>();
        ((FakeKeyboardProxy)(object)keyboard).State = state;

        return keyboard;
    }

    public static object Evaluate(
        MethodInfo method,
        FakeOutlookPageState state,
        object?[]? args,
        string? selector,
        int index = 0)
    {
        Type resultType = method.ReturnType.GetGenericArguments()[0];
        string expression = args is { Length: > 0 } ? args[0]?.ToString() ?? string.Empty : string.Empty;
        object? argument = args is { Length: > 1 } ? args[1] : null;

        if (resultType == typeof(string[]))
        {
            if (state.IsComposerDiagnosticScript(expression))
            {
                state.ComposerDiagnosticArguments.Add(argument?.ToString() ?? string.Empty);

                return state.ThrowOnComposerDiagnostic
                    ? Task.FromException<string[]>(new TimeoutException("diagnóstico del compositor simulado caído"))
                    : Task.FromResult(state.ComposerDiagnostics);
            }

            // S179: el barrido del contenido de la página devuelve los correos que la prueba preparó.
            if (state.IsPageEmailSweepScript(expression))
            {
                return Task.FromResult(state.PageEmails.ToArray());
            }

            return Task.FromResult(state.Labels);
        }

        if (resultType == typeof(bool))
        {
            string target = argument?.ToString() ?? string.Empty;
            return Task.FromResult(state.EvaluateBoolScript(expression, target));
        }

        // S175: la lectura del estado de carga de la página del descarte no espera ningún valor de vuelta.
        if (resultType == typeof(JsonElement) || resultType == typeof(JsonElement?))
        {
            return Task.FromResult((JsonElement?)null);
        }

        if (resultType == typeof(string))
        {
            state.OnFieldRead?.Invoke(selector ?? string.Empty);
            string fieldText = state.ResolveFieldText(selector, expression, index);

            return Task.FromResult(fieldText);
        }

        throw new NotSupportedException($"EvaluateAsync<{resultType.Name}>");
    }
}
