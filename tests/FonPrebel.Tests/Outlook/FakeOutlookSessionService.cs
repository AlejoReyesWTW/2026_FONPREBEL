using FonPrebel.Application.Interfaces;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// Doble del motor de sesión de Outlook para las pruebas de la fase 4: responde lo que la prueba preparó y
/// cuenta cuántas veces se le pidió asegurar la sesión. La sesión de verdad se prueba en
/// <see cref="OutlookSessionServiceTests"/> con el doble del navegador.
/// </summary>
internal sealed class FakeOutlookSessionService : IOutlookSessionService, IOutlookSessionAccountReporter
{
    private readonly Queue<OutlookSessionResult> _results = new();

    /// <summary>
    /// S150: la cuenta que la sesión reporta, para que la sonda de conexión pueda nombrarla; nula es «no se pudo
    /// leer la cuenta de la sesión».
    /// </summary>
    public string? SignedInAccount { get; set; }

    /// <summary>Resultado por omisión: la sesión de Outlook ya está activa.</summary>
    public static OutlookSessionResult ActiveResult { get; } =
        new(OutlookSessionOutcome.Active, 0, "La sesión de Outlook ya estaba activa.");

    /// <summary>Resultado de dos intentos fallidos: la tanda se detiene y el lote queda reanudable.</summary>
    public static OutlookSessionResult FailedResult { get; } =
        new(OutlookSessionOutcome.Failed, 2, "Outlook no quedó con la sesión activa después de dos intentos: el envío de correos se detiene.");

    public int EnsureCalls { get; private set; }

    /// <summary>S102: modo pedido en cada comprobación, en orden.</summary>
    public List<OutlookSessionMode> Modes { get; } = [];

    /// <summary>S102: último modo pedido; nulo si todavía no se pidió sesión.</summary>
    public OutlookSessionMode? LastMode => Modes.Count > 0 ? Modes[^1] : null;

    /// <summary>Se ejecuta en cada comprobación de sesión, antes de responder: observa el orden (B6).</summary>
    public Action? OnEnsure { get; set; }

    /// <summary>Se completa cuando la espera de sesión bloqueada entra a esperar (B5).</summary>
    public TaskCompletionSource<bool> WaitStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Func<CancellationToken, Task<OutlookSessionResult>>? _handler;

    public OutlookSessionStatus Status { get; private set; } = OutlookSessionStatus.Idle;

    public event EventHandler<OutlookSessionStatus>? StatusChanged;

    /// <summary>Publica un estado a mano, como lo hace el motor real en cada cambio (§2.30 r4).</summary>
    public void Publish(OutlookSessionPhase phase, string message)
    {
        Status = new OutlookSessionStatus(phase, message, DateTime.UtcNow);
        StatusChanged?.Invoke(this, Status);
    }

    /// <summary>Resultados de <see cref="EnsureSessionAsync"/>, en orden.</summary>
    public void Enqueue(params OutlookSessionResult[] results)
    {
        foreach (OutlookSessionResult result in results)
        {
            _results.Enqueue(result);
        }
    }

    /// <summary>
    /// Deja la comprobación de sesión esperando sin tope hasta que se cancele, como el doble factor de Outlook
    /// (§2.30 r4): una parada que no cancele la espera deja la tanda colgada para siempre (B5).
    /// </summary>
    public void WaitUntilCancelled()
    {
        _handler = async cancellationToken =>
        {
            WaitStarted.TrySetResult(true);
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);

            return ActiveResult;
        };
    }

    /// <summary>S166: deja un manejador a medida, para observar el estado del arriendo mientras corre.</summary>
    public void UseHandler(Func<CancellationToken, Task<OutlookSessionResult>> handler) => _handler = handler;

    public Task<OutlookSessionResult> EnsureSessionAsync(
        CancellationToken cancellationToken = default,
        OutlookSessionMode mode = OutlookSessionMode.Send)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureCalls++;
        Modes.Add(mode);
        OnEnsure?.Invoke();

        if (_handler is not null)
        {
            return _handler(cancellationToken);
        }

        OutlookSessionResult result = _results.Count > 0 ? _results.Dequeue() : ActiveResult;

        Status = new OutlookSessionStatus(
            result.SessionActive ? OutlookSessionPhase.Active : OutlookSessionPhase.Expired,
            result.Message,
            DateTime.UtcNow);
        StatusChanged?.Invoke(this, Status);

        return Task.FromResult(result);
    }
}
