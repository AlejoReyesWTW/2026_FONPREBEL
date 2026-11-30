namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Una comprobación de conexión concreta (§2.14): los archivos o el correo.
/// </summary>
/// <remarks>
/// La sonda mide y responde <see cref="ConnectionProbeStatus.Online"/>, <see cref="ConnectionProbeStatus.Offline"/>
/// o <see cref="ConnectionProbeStatus.Unknown"/>; medir despacio no cambia el estado, porque no hay umbral
/// de lentitud ni estado amarillo (S44). Cada llamada lee la configuración guardada, así que un cambio en
/// Configuración se refleja en la siguiente comprobación sin reiniciar.
/// </remarks>
public interface IConnectionProbe
{
    /// <summary>Clave estable del destino; agrupa su mini-log y su punto de estado.</summary>
    string TargetKey { get; }

    /// <summary>Nombre visible del destino.</summary>
    string TargetName { get; }

    /// <summary>Comprueba el destino y devuelve el resultado tipado, sin lanzar por un fallo de red.</summary>
    Task<ConnectionProbeResult> ProbeAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Claves estables de los destinos de conexión (§2.14). La pantalla Conexiones reconoce el destino de los
/// archivos para escribir su rótulo dinámico (S52) sin depender de la capa que implementa la sonda.
/// </summary>
public static class ConnectionProbeKeys
{
    /// <summary>Destino de los archivos: la BASE, la PLANILLA y la carpeta de salida.</summary>
    public const string Files = "file-server";
}
