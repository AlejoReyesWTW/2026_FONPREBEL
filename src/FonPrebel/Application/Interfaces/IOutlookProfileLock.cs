namespace FonPrebel.Application.Interfaces;

/// <summary>
/// §2.14 y §2.30 (S69): un solo uso del perfil de Edge de Outlook a la vez — la comprobación de conexión o una
/// tanda de envío. Es lo que impide que el rechequeo de cada dos minutos abra un segundo Edge sobre la misma
/// carpeta mientras la tanda de envío tiene el suyo abierto.
/// </summary>
public interface IOutlookProfileLock
{
    /// <summary>
    /// Toma el perfil sin esperar. Devuelve el arriendo cuando quedó tomado, o nulo si ya está en uso: la
    /// comprobación de conexión usa esto para leer el estado guardado en vez de abrir otro navegador.
    /// </summary>
    IDisposable? TryEnter();

    /// <summary>Toma el perfil esperando el turno; la tanda de envío lo tiene tomado mientras dura.</summary>
    Task<IDisposable> EnterAsync(CancellationToken cancellationToken = default);
}
