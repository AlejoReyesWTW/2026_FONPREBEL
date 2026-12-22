namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Genera el identificador único y legible de un lote (<c>Batch.Code</c>, §2.8 reglas 1 a 3; S143) y sabe leerlo
/// de vuelta, para que el formato viva en un solo lugar.
/// </summary>
/// <remarks>
/// <para>
/// S143: el identificador del lote es <c>LOT-</c> más el número consecutivo de tres dígitos —<c>LOT-048</c>—,
/// sin año ni mes. La fecha de la ejecución y el periodo procesado viajan en la ruta y en la ficha del lote, no
/// en el código.
/// </para>
/// <para>
/// El identificador no se inventa por lote: el número de secuencia lo aporta quien crea el lote, que es el único
/// que conoce los lotes ya guardados, y nunca se repite entre dos lotes distintos.
/// </para>
/// </remarks>
public interface IBatchCodeGenerator
{
    /// <summary>Arma el identificador del lote con su número consecutivo: <c>LOT-001</c>, <c>LOT-048</c>.</summary>
    /// <param name="sequence">Número consecutivo del lote: 1 para el primero; nunca se repite.</param>
    string Generate(int sequence);

    /// <summary>
    /// Lee el número consecutivo de un identificador ya guardado. Reconoce el formato nuevo (<c>LOT-048</c>) y
    /// los códigos viejos con año y mes (<c>2026-11-045</c>, <c>2026-NOV-045</c>), de modo que la numeración
    /// continúe desde el mayor número usado aunque los lotes anteriores conserven su código.
    /// </summary>
    bool TryReadSequence(string code, out int sequence);
}
