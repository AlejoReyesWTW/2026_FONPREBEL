using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Services;

/// <summary>
/// T3 y Anexo F.7: las corridas vivas de esta sesión, en memoria y sin persistencia. Un solo candado protege el
/// conjunto porque la pantalla marca desde el flujo de la corrida y la lectura del estado corre en paralelo.
/// </summary>
/// <remarks>
/// Marcar dos veces la misma ejecución no duplica nada y marcar como detenida una que no estaba no falla: el
/// registro informa, no decide. Quien decide si un lote está interrumpido es
/// <see cref="InterruptedExecutionService"/>.
/// </remarks>
public sealed class LiveRunRegistry : ILiveRunRegistry
{
    private readonly HashSet<int> _running = [];
    private readonly object _gate = new();

    /// <inheritdoc />
    public void MarkRunning(int executionId)
    {
        lock (_gate)
        {
            _running.Add(executionId);
        }
    }

    /// <inheritdoc />
    public void MarkStopped(int executionId)
    {
        lock (_gate)
        {
            _running.Remove(executionId);
        }
    }

    /// <inheritdoc />
    public bool IsRunning(int executionId)
    {
        lock (_gate)
        {
            return _running.Contains(executionId);
        }
    }
}
