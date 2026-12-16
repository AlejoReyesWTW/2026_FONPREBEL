using FonPrebel.Domain.Enums;

namespace FonPrebel.Application.Interfaces;

/// <summary>Resultado de leer el login del correo activo (§2.30 r3, T12).</summary>
public enum EmailLoginOutcome
{
    /// <summary>Hay correo activo y su contraseña se descifró en este perfil de Windows.</summary>
    Ready = 0,

    /// <summary>No hay correo activo o el correo activo no tiene contraseña guardada.</summary>
    NotConfigured = 1,

    /// <summary>
    /// Hay correo activo con un secreto que no se descifra en este perfil (§2.10): hay que volver a
    /// escribir la contraseña desde la pantalla, sin perder el historial operativo.
    /// </summary>
    NotRecoverable = 2,
}

/// <summary>
/// §2.30 r3: cuenta y contraseña del correo activo, listas para que el motor de envío ingrese a Outlook
/// web. La contraseña sólo viaja cuando <see cref="Outcome"/> es <see cref="EmailLoginOutcome.Ready"/> y
/// nunca se registra en las bitácoras.
/// </summary>
/// <param name="Outcome">Motivo del resultado.</param>
/// <param name="Account">Cuenta del correo activo; nula si no hay ninguno.</param>
/// <param name="Password">Contraseña descifrada, sólo en memoria; nula salvo en <see cref="EmailLoginOutcome.Ready"/>.</param>
public sealed record EmailLoginResult(EmailLoginOutcome Outcome, string? Account, string? Password)
{
    /// <summary>Indica si el login quedó listo para usarse.</summary>
    public bool Succeeded => Outcome == EmailLoginOutcome.Ready;
}

/// <summary>
/// §2.9.3 y §2.30 (spec 0.31): superficie mínima de la credencial de correo. Lee el login activo con la
/// contraseña descifrada bajo demanda (T12), guarda la pareja correo y contraseña, elimina el correo sin
/// borrar la fila, cuenta cuántos correos se han puesto y anota el estado de la sesión.
/// </summary>
/// <remarks>
/// El reemplazo de la credencial anterior con contraseña anterior, nueva y confirmación se retiró en la
/// versión 0.31: con Edge y Outlook web la contraseña vive en el ingreso al correo y se cambia editando el
/// campo (S67, §2.9.3 r6). Este servicio descifra el login sólo para el motor de envío; la pantalla lee la
/// contraseña guardada a través del almacén para mostrarla enmascarada (spec 0.33, S72).
/// </remarks>
public interface IEmailCredentialService
{
    /// <summary>
    /// Lee el login del correo activo y descifra su contraseña en memoria. No la registra ni la muestra.
    /// </summary>
    Task<EmailLoginResult> ReadActiveLoginAsync(CancellationToken cancellationToken = default);

    /// <summary>Guarda la pareja correo y contraseña con la semántica de <see cref="IEmailSettingsStore"/>.</summary>
    Task<ConfigurationWriteResult> SaveAsync(
        string? account,
        string? password,
        CancellationToken cancellationToken = default);

    /// <summary>Elimina el correo activo marcándolo inactivo y limpiando el secreto, sin borrar la fila.</summary>
    Task<ConfigurationWriteResult> DeleteAsync(CancellationToken cancellationToken = default);

    /// <summary>Cuántas filas de correo hay: cuántos correos se han puesto en la aplicación.</summary>
    Task<ConfigurationIntResult> CountAsync(CancellationToken cancellationToken = default);

    /// <summary>Anota el estado de la sesión de Outlook y el momento en que se comprobó (§2.30 r5).</summary>
    Task<ConfigurationWriteResult> UpdateSessionStateAsync(
        EmailSessionState state,
        DateTime checkedAtUtc,
        CancellationToken cancellationToken = default);
}
