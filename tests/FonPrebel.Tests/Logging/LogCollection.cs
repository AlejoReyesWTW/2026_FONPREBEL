namespace FonPrebel.Tests.Logging;

/// <summary>
/// Colección sin paralelismo para las pruebas que miran las tres bitácoras reales en disco. La bitácora de la
/// aplicación es global, así que estas pruebas la redirigen a su carpeta temporal: correr en paralelo con otras
/// pruebas dejaría líneas ajenas dentro de los archivos que se están comprobando.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LogCollection
{
    /// <summary>Nombre de la colección.</summary>
    public const string Name = "bitacoras-en-disco";
}
