namespace FonPrebel.Domain.Enums;

/// <summary>
/// §2.30 r5 (spec 0.31): estado de la sesión de Outlook guardado en la fila activa de
/// <c>EmailConfiguration</c>. Se guarda como <c>TEXT</c> con el nombre del valor, como el resto de las
/// enumeraciones (§1 del diseño de datos).
/// </summary>
public enum EmailSessionState
{
    /// <summary>La última comprobación dejó una sesión iniciada en Edge.</summary>
    ACTIVA = 0,

    /// <summary>La última comprobación no encontró sesión activa: hay que ingresar de nuevo (§2.30 r6).</summary>
    CADUCADA = 1,
}
