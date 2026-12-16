namespace FonPrebel.Application.Interfaces;

/// <summary>
/// §2.14 (spec 0.31): comprobación del correo con la configuración guardada. La implementación es
/// <c>OutlookSessionConnectionCheck</c> (T12): por omisión valida la sesión de Outlook de verdad a través del
/// motor de la trampilla por Edge y Outlook web —el mismo camino del rechequeo automático cada dos minutos y
/// de la comprobación manual—, y sólo mientras una tanda de envío tiene tomado el perfil de Edge de Outlook
/// (<see cref="IOutlookProfileLock"/>) lee el estado de la sesión que la base local ya guarda, sin abrir un
/// segundo Edge sobre el mismo perfil.
/// </summary>
/// <remarks>
/// La comprobación nunca afirma verde sin una comprobación real: sin correo activo es «sin configurar»; con la
/// sesión de Outlook activa tras la comprobación real responde; con la sesión caducada o una falla de Edge falla
/// con su motivo; y sin contraseña utilizable o sin sesión comprobada sigue
/// <see cref="ConnectionProbeStatus.Unknown"/>. Una implementación nunca debe reportar verde sin un estado de
/// sesión comprobado.
/// </remarks>
public interface IEmailConnectionCheck
{
    /// <summary>Comprueba el correo con la configuración guardada y devuelve el resultado tipado.</summary>
    Task<ConnectionProbeResult> CheckAsync(EmailSettings settings, CancellationToken cancellationToken = default);
}

/// <summary>
/// §2.14 (spec 0.33, S71): una sonda de correo que puede decir qué cuenta está validando antes de
/// comprobarla, para que la bitácora de ejecución nombre la cuenta en cada línea del chequeo, incluida la
/// de arranque. Informa la cuenta, nunca la contraseña.
/// </summary>
public interface IEmailAccountProbe
{
    /// <summary>Cuenta activa que se validará, o nula cuando no hay un correo configurado.</summary>
    Task<string?> ReadAccountAsync(CancellationToken cancellationToken = default);
}
