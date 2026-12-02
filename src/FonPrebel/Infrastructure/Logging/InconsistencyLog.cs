using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace FonPrebel.Infrastructure.Logging;

/// <summary>
/// Bitácora de incongruencias de datos (S57): las diferencias entre la BASE y la PLANILLA que dejaron un grupo
/// sin completar. Es la que se revisa para decidir qué corregir, así que recibe sólo esas líneas, mientras
/// <c>ejecucion.log</c> conserva el recorrido completo y <c>errores.log</c> sigue reservado a las fallas de la
/// aplicación.
/// </summary>
/// <remarks>
/// La separación se hace con una marca en el evento, no con un nivel: una incongruencia es un aviso —el resto
/// del archivo se completó— y no una falla. Un destino filtra por esa marca en
/// <see cref="FonPrebelLogging.CreateConfiguration"/>.
/// </remarks>
public static class InconsistencyLog
{
    /// <summary>
    /// Registra una incongruencia como aviso. La línea queda en <c>ejecucion.log</c> en el orden de la corrida y,
    /// por la marca, también en <c>inconsistencias.log</c>.
    /// </summary>
    public static void Write(ILogger logger, string text)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(text);

        // El texto va como argumento de la plantilla y no como la plantilla misma: un motivo con llaves no
        // cambia la línea que lee el analista. El formato `l` deja el texto literal, sin comillas alrededor.
        logger.ForContext(LogPropertyNames.Inconsistencia, true).Warning("{Incongruencia:l}", text);
    }

    /// <summary>Indica si el evento lleva la marca de incongruencia de datos.</summary>
    public static bool IsInconsistency(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        return logEvent.Properties.TryGetValue(LogPropertyNames.Inconsistencia, out LogEventPropertyValue? value)
               && value is ScalarValue { Value: true };
    }
}
