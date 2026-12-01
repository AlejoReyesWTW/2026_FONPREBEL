namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Qué corridas están vivas en esta sesión de la aplicación (T3, Anexo F.7): el registro que distingue un lote
/// que se está ejecutando ahora mismo de uno que quedó en <c>EJECUTANDO</c> porque su proceso murió.
/// </summary>
/// <remarks>
/// <para>
/// El registro vive en memoria y dura lo que dura el proceso: un cierre inesperado, un reinicio del equipo o una
/// excepción terminal lo borran junto con la corrida, que es exactamente lo que se quiere detectar. No se
/// persiste nada: la verdad de «sigue vivo» la tiene este proceso, no la base.
/// </para>
/// <para>
/// Es seguro entre hilos porque la pantalla marca el inicio y el fin desde el flujo de la corrida, mientras la
/// lectura del estado corre en segundo plano.
/// </para>
/// </remarks>
public interface ILiveRunRegistry
{
    /// <summary>Registra que la ejecución indicada está corriendo en esta sesión.</summary>
    void MarkRunning(int executionId);

    /// <summary>
    /// Deja de considerarla viva: la corrida terminó, se canceló o falló. Desde acá, si la base sigue diciendo
    /// <c>EJECUTANDO</c>, es una corrida interrumpida (Anexo F.7).
    /// </summary>
    void MarkStopped(int executionId);

    /// <summary>Indica si esa ejecución está viva en esta sesión.</summary>
    bool IsRunning(int executionId);
}
