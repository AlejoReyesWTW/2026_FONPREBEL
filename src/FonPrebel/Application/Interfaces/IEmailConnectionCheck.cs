namespace FonPrebel.Application.Interfaces;

/// <summary>
/// §2.14 (spec 0.31): comprobación del correo con la configuración guardada. La implementación es
/// <c>OutlookSessionConnectionCheck</c> (T12): lee el estado de la sesión de Outlook que la base local ya guarda
/// —el que anota el motor de la trampilla por Edge, §2.30 r5— y no abre el navegador, porque la sonda de
/// conexiones corre sola cada dos minutos y abrir una ventana molestaría al analista.
/// </summary>
/// <remarks>
/// La comprobación nunca afirma verde sin un dato real: sin correo activo es «sin configurar», con la sesión de
/// Outlook activa responde, con la sesión caducada falla con su motivo y sin comprobar sigue
/// <see cref="ConnectionProbeStatus.Unknown"/>. Una implementación nunca debe reportar verde sin un estado de
/// sesión comprobado.
/// </remarks>
public interface IEmailConnectionCheck
{
    /// <summary>Comprueba el correo con la configuración guardada y devuelve el resultado tipado.</summary>
    Task<ConnectionProbeResult> CheckAsync(EmailSettings settings, CancellationToken cancellationToken = default);
}
