using Serilog.Core;
using Serilog.Events;

namespace FonPrebel.Infrastructure.Logging;

/// <summary>
/// Destino que sólo deja pasar al destino real los eventos que cumplen el filtro (S57). Serilog no permite
/// filtrar por propiedad dentro de una sola rama de la composición, así que la bitácora de incongruencias se
/// arma envolviendo su destino diario con este filtro, sin duplicar ni reescribir archivos a mano.
/// </summary>
internal sealed class FilteredLogEventSink : ILogEventSink, IDisposable
{
    private readonly ILogEventSink _inner;
    private readonly Func<LogEvent, bool> _filter;

    public FilteredLogEventSink(ILogEventSink inner, Func<LogEvent, bool> filter)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _filter = filter ?? throw new ArgumentNullException(nameof(filter));
    }

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        if (_filter(logEvent))
        {
            _inner.Emit(logEvent);
        }
    }

    public void Dispose()
    {
        if (_inner is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
