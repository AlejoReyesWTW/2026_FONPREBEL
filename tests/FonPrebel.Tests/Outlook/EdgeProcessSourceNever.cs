using FonPrebel.Application.Services;

namespace FonPrebel.Tests.Outlook;

/// <summary>Fuente de procesos sin procesos: el limpiador no tiene nada que cerrar en estas pruebas.</summary>
public sealed class EdgeProcessSourceNever : IOutlookEdgeProcessSource
{
    public IReadOnlyList<OutlookEdgeProcessSnapshot> ListEdgeProcesses() => [];

    public bool TryCloseWindow(int processId, TimeSpan wait) => true;

    public bool TryForceKill(int processId) => true;
}
