using System.Reflection;
using FonPrebel.Infrastructure.Outlook;
using Microsoft.Playwright;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// Conductor de Playwright de mentira para las pruebas del ciclo de vida del contexto propio (S172).
/// Igual que <see cref="FakePlaywrightPage"/> para la página: ningún contexto es real, cada uno anota sus
/// llamadas y el conductor deja una secuencia entrelazada de aperturas y cierres para poder afirmar el
/// orden («launch», «close») sin abrir Edge de verdad.
/// </summary>
public sealed class FakePlaywrightDriver
{
    private int _launches;

    /// <summary>Contextos entregados por cada apertura, en orden.</summary>
    public List<FakeBrowserContext> Contexts { get; } = [];

    /// <summary>Secuencia entrelazada: «launch» por cada apertura y «close» por cada cierre de contexto.</summary>
    public List<string> Sequence { get; } = [];

    public IPlaywright CreatePlaywright()
    {
        IPlaywright playwright = DispatchProxy.Create<IPlaywright, FakePlaywrightProxy>();
        ((FakePlaywrightProxy)(object)playwright).Driver = this;

        return playwright;
    }

    internal Task<IBrowserContext> Launch(string profileDirectory)
    {
        int number = ++_launches;
        FakeBrowserContext context = new(number, Sequence);

        Contexts.Add(context);
        Sequence.Add("launch");

        return Task.FromResult<IBrowserContext>(context.Proxy);
    }
}

public class FakePlaywrightProxy : DispatchProxy
{
    public FakePlaywrightDriver Driver { get; set; } = new();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        targetMethod!.Name switch
        {
            "get_Chromium" => FakeBrowserTypeProxy.Create(Driver),
            "Dispose" => null,
            _ => throw new NotSupportedException($"IPlaywright.{targetMethod.Name}"),
        };
}

public class FakeBrowserTypeProxy : DispatchProxy
{
    private FakePlaywrightDriver? _driver;

    public static IBrowserType Create(FakePlaywrightDriver driver)
    {
        IBrowserType browserType = DispatchProxy.Create<IBrowserType, FakeBrowserTypeProxy>();
        ((FakeBrowserTypeProxy)(object)browserType)._driver = driver;

        return browserType;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        targetMethod!.Name switch
        {
            "LaunchPersistentContextAsync" => _driver!.Launch((string)args![0]!),
            _ => throw new NotSupportedException($"IBrowserType.{targetMethod.Name}"),
        };
}

/// <summary>Contexto de mentira: una sola página ya abierta, su cierre anotado y su fallo a pedido.</summary>
public sealed class FakeBrowserContext
{
    public FakeBrowserContext(int number, List<string> sequence)
    {
        Number = number;
        _sequence = sequence;
        Page = FakePlaywrightPage.Create(new FakeOutlookPageState
        {
            Url = "https://outlook.office.com/mail/",
            Title = "Outlook",
        });
    }

    private readonly List<string> _sequence;

    public int Number { get; }

    public IPage Page { get; }

    public int CloseCalls { get; private set; }

    /// <summary>Falla a pedido en el cierre del contexto, como una ventana que ya se fue.</summary>
    public bool FailClose { get; set; }

    public IBrowserContext Proxy
    {
        get
        {
            IBrowserContext context = DispatchProxy.Create<IBrowserContext, FakeContextProxy>();
            FakeContextProxy proxy = (FakeContextProxy)(object)context;
            proxy.Context = this;

            return context;
        }
    }

    private class FakeContextProxy : DispatchProxy
    {
        public FakeBrowserContext? Context { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.Name switch
            {
                "get_Pages" => (IReadOnlyList<IPage>)[Context!.Page],
                "NewPageAsync" => Task.FromResult(Context!.Page),
                "CloseAsync" => Close(),
                // S176: el descarte de la sesión limpia las cookies del contexto antes de borrar el perfil.
                "ClearCookiesAsync" => Task.CompletedTask,
                _ => throw new NotSupportedException($"IBrowserContext.{targetMethod.Name}"),
            };

        private object Close()
        {
            Context!.CloseCalls++;
            Context._sequence.Add("close");

            return Context.FailClose
                ? Task.FromException(new TimeoutException("el contexto de mentira no pudo cerrarse"))
                : Task.CompletedTask;
        }
    }
}
