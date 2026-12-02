using System.IO;

namespace FonPrebel.Infrastructure.Logging;

/// <summary>
/// Escritura de las bitácoras del día (§2.29, spec 0.29, regla 5): el vaciado no se hace por fuera mientras el
/// archivo está abierto, lo hace el mismo destino que lo tiene abierto.
/// </summary>
public interface ILogFileWriter
{
    /// <summary>Vacía el archivo de la bitácora indicada del día indicado, y sólo ese.</summary>
    /// <param name="day">Día de la carpeta <c>YYYY-MM-DD</c>.</param>
    /// <param name="fileName">Nombre exacto de la bitácora, por ejemplo <c>ejecucion.log</c>.</param>
    void Clear(DateOnly day, string fileName);
}
