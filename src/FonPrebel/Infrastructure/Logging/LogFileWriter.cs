namespace FonPrebel.Infrastructure.Logging;

/// <summary>
/// Vaciado de las bitácoras del día a través de los destinos que las tienen abiertas (§2.29, spec 0.29, regla 5).
/// </summary>
/// <remarks>
/// El archivo lo tiene abierto el destino diario de Serilog. Borrarlo por fuera mientras está abierto deja al
/// escritor con una posición que ya no existe; por eso el vaciado entra al mismo candado del destino, cierra el
/// archivo del día y recién ahí lo deja en cero. La próxima línea lo vuelve a abrir.
/// </remarks>
internal sealed class LogFileWriter : ILogFileWriter
{
    private readonly IReadOnlyDictionary<string, DailyFileSink> _sinks;

    internal LogFileWriter(IReadOnlyDictionary<string, DailyFileSink> sinks)
    {
        _sinks = sinks ?? throw new ArgumentNullException(nameof(sinks));
    }

    /// <inheritdoc />
    public void Clear(DateOnly day, string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        if (!_sinks.TryGetValue(fileName, out DailyFileSink? sink))
        {
            throw new ArgumentException($"No hay una bitácora abierta con el nombre «{fileName}».", nameof(fileName));
        }

        sink.Clear(day);
    }
}
