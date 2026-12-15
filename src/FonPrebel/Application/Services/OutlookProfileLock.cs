using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Services;

/// <summary>
/// §2.14 y §2.30 (S69): un solo uso del perfil de Edge de Outlook a la vez. Un semáforo de un puesto entrega
/// arriendos que se sueltan una sola vez al liberarse, así que la comprobación de conexión y la tanda de envío
/// nunca abren dos navegadores sobre la misma carpeta.
/// </summary>
public sealed class OutlookProfileLock : IOutlookProfileLock
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <inheritdoc />
    public IDisposable? TryEnter() => _gate.Wait(0) ? new Lease(_gate) : null;

    /// <inheritdoc />
    public async Task<IDisposable> EnterAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        return new Lease(_gate);
    }

    /// <summary>Arriendo del perfil: suelta el puesto una sola vez aunque se libere dos veces.</summary>
    private sealed class Lease : IDisposable
    {
        private SemaphoreSlim? _gate;

        public Lease(SemaphoreSlim gate) => _gate = gate;

        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }
}
