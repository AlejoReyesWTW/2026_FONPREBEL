namespace FonPrebel.Infrastructure.Logging;

/// <summary>
/// Nombres de las propiedades enriquecidas que exige S17 en cada línea de bitácora. Se escriben en
/// español porque son los nombres visibles del archivo de log, no identificadores internos.
/// </summary>
public static class LogPropertyNames
{
    /// <summary>Identificador legible del lote en curso.</summary>
    public const string Lote = "Lote";

    /// <summary>Número o identificador de la ejecución en curso.</summary>
    public const string Ejecucion = "Ejecucion";

    /// <summary>Fase del proceso (1 a 5).</summary>
    public const string Fase = "Fase";

    /// <summary>Resultado de la operación registrada.</summary>
    public const string Resultado = "Resultado";

    /// <summary>
    /// Marca una línea como incongruencia de datos entre la BASE y la PLANILLA (S57). Es la marca que separa la
    /// bitácora de incongruencias de las otras dos, y no se imprime en la línea.
    /// </summary>
    public const string Inconsistencia = "Inconsistencia";

    /// <summary>Orden en que las propiedades aparecen en la línea del archivo.</summary>
    public static readonly IReadOnlyList<string> Ordered = new[] { Lote, Ejecucion, Fase, Resultado };
}
