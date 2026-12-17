using System.Reflection;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// IPage/ILocator/IKeyboard falsos para probar el envío real de <c>PlaywrightOutlookBrowser</c> sin abrir Edge.
/// La página simulada expone qué selectores están visibles, registra lo que el navegador hace sobre ella y
/// permite cambiar el DOM desde callbacks (abrir o cerrar el compositor).
/// </summary>
public sealed class FakeOutlookPageState
{
    public string Url { get; set; } = "https://outlook.office.com/mail/";

    public string Title { get; set; } = "Outlook";

    public string[] Labels { get; set; } = [];

    public HashSet<string> VisibleSelectors { get; } = new(StringComparer.Ordinal);

    public List<string> Actions { get; } = [];

    public List<string> FilledValues { get; } = [];

    public List<string> DocumentKeys { get; } = [];

    public int FileInputs { get; set; } = 1;

    public Action<string>? OnClick { get; set; }

    public Action<string, string>? OnFill { get; set; }

    public Action<string>? OnDocumentKey { get; set; }

    public Action<string>? OnSetFiles { get; set; }

    public bool IsVisible(string selector) => VisibleSelectors.Contains(selector);

    public int Count(string selector) =>
        selector == OutlookComposerSelectors.FileInputSelector && FileInputs > 0 ? FileInputs : IsVisible(selector) ? 1 : 0;

    public void Click(string selector)
    {
        Actions.Add("click:" + selector);
        OnClick?.Invoke(selector);
    }

    public void Fill(string selector, string value)
    {
        Actions.Add("fill:" + selector);
        FilledValues.Add(value);
        OnFill?.Invoke(selector, value);
    }

    public void Press(string selector, string key)
    {
        Actions.Add("press:" + selector + ":" + key);
    }

    public void PressDocument(string key)
    {
        DocumentKeys.Add(key);
        OnDocumentKey?.Invoke(key);
    }

    public void SetFiles(string selector, string path)
    {
        Actions.Add("file:" + selector + ":" + path);
        OnSetFiles?.Invoke(path);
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
            "get_Keyboard" => FakeLocatorFactory.Keyboard(State),
            "TitleAsync" => Task.FromResult(State.Title),
            "Locator" => FakeLocatorFactory.Locator(State, (string)args![0]!),
            "EvaluateAsync" => FakeLocatorFactory.Evaluate(targetMethod, State.Labels),
            _ => throw new NotSupportedException($"IPage.{name}"),
        };
    }
}

public class FakeLocatorProxy : DispatchProxy
{
    public FakeOutlookPageState State { get; set; } = new();

    public string Selector { get; set; } = string.Empty;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        string name = targetMethod!.Name;

        switch (name)
        {
            case "get_First":
            case "Nth":
                return this;
            case "IsVisibleAsync":
                return Task.FromResult(State.IsVisible(Selector));
            case "FillAsync":
                State.Fill(Selector, (string)args![0]!);
                return Task.CompletedTask;
            case "ClickAsync":
                State.Click(Selector);
                return Task.CompletedTask;
            case "PressAsync":
                State.Press(Selector, (string)args![0]!);
                return Task.CompletedTask;
            case "SetInputFilesAsync":
                State.SetFiles(Selector, args![0]?.ToString() ?? string.Empty);
                return Task.CompletedTask;
            case "CountAsync":
                return Task.FromResult(State.Count(Selector));
            case "GetAttributeAsync":
                return Task.FromResult<string?>(null);
            case "EvaluateAsync":
                return FakeLocatorFactory.Evaluate(targetMethod, State.Labels);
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
            default:
                throw new NotSupportedException($"IKeyboard.{targetMethod.Name}");
        }
    }
}

internal static class FakeLocatorFactory
{
    public static ILocator Locator(FakeOutlookPageState state, string selector)
    {
        ILocator locator = DispatchProxy.Create<ILocator, FakeLocatorProxy>();
        FakeLocatorProxy proxy = (FakeLocatorProxy)(object)locator;
        proxy.State = state;
        proxy.Selector = selector;

        return locator;
    }

    public static IKeyboard Keyboard(FakeOutlookPageState state)
    {
        IKeyboard keyboard = DispatchProxy.Create<IKeyboard, FakeKeyboardProxy>();
        ((FakeKeyboardProxy)(object)keyboard).State = state;

        return keyboard;
    }

    public static object Evaluate(MethodInfo method, string[] labels)
    {
        Type resultType = method.ReturnType.GetGenericArguments()[0];

        if (resultType == typeof(string[]))
        {
            return Task.FromResult(labels);
        }

        if (resultType == typeof(string))
        {
            return Task.FromResult(string.Empty);
        }

        throw new NotSupportedException($"EvaluateAsync<{resultType.Name}>");
    }
}
