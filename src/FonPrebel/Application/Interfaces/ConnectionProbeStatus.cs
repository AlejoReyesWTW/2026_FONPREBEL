namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Estado visible de una conexión (§2.14, ficha V6, S44). Después de una comprobación real el punto de
/// estado sólo puede mostrarse verde (responde) o rojo con su motivo (no responde); sin comprobación queda
/// gris. No existe un estado intermedio de lentitud.
/// </summary>
/// <remarks>
/// <see cref="Unknown"/> y <see cref="Checking"/> existen para no mentir: mientras no haya una
/// comprobación efectiva, la pantalla no afirma ni que la conexión responde ni que falló. Una respuesta
/// que tardó segundos sigue siendo <see cref="Online"/>: la lentitud no es un estado (§2.14, S44).
/// </remarks>
public enum ConnectionProbeStatus
{
    /// <summary>No se comprobó nada todavía, o no había configuración para comprobar.</summary>
    Unknown = 0,

    /// <summary>La comprobación está en curso.</summary>
    Checking = 1,

    /// <summary>Comprobado: el destino responde.</summary>
    Online = 2,

    /// <summary>Comprobado: el destino no responde.</summary>
    Offline = 3,
}
