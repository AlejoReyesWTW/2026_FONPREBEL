using FonPrebel.Application.Interfaces;

namespace FonPrebel.Application.Services;

/// <summary>
/// Decisión final de una comprobación de conexión (§2.14, S44): respondió (verde «Responde») o falló (rojo
/// con su motivo). No hay un tercer estado que clasificar: la lentitud no cambia el resultado, así que una
/// respuesta que tardó segundos sigue siendo verde.
/// </summary>
/// <remarks>
/// La clase se conserva como único dueño de esa decisión aunque hoy sea un paso directo: el monitor nunca
/// decide por su cuenta qué estado devuelve una sonda, y el día que la comprobación necesite una regla
/// adicional (por ejemplo, descartar un resultado incoherente) el cambio vive aquí y no en el bucle.
/// </remarks>
public static class ConnectionStatePolicy
{
    /// <summary>
    /// Resuelve el estado que la pantalla puede afirmar a partir del resultado de la sonda: verde si
    /// respondió, rojo con su motivo si no respondió y gris si la comprobación no se pudo hacer. No hay
    /// umbral de lentitud ni estado amarillo (S44).
    /// </summary>
    /// <param name="result">Resultado terminado de la sonda.</param>
    public static ConnectionProbeResult Resolve(ConnectionProbeResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result;
    }
}
