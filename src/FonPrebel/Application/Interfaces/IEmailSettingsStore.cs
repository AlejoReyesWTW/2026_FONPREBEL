using FonPrebel.Domain.Enums;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// §2.9.3 (spec 0.31 y 0.33): lo que la pantalla sabe del correo activo —la cuenta, si hay una contraseña
/// guardada, el estado de la sesión de Outlook y cuándo se comprobó (§2.30 r5)—. Desde la versión 0.33 la
/// contraseña guardada viaja descifrada sólo para mostrarla enmascarada en Configuración (§2.9.3 r6) y nunca
/// se registra en la bitácora.
/// </summary>
/// <param name="Account">Cuenta del correo activo; nula si no hay ninguno.</param>
/// <param name="HasPassword">Verdadero si el correo activo tiene una contraseña cifrada guardada.</param>
/// <param name="SessionState">Estado de la sesión de Outlook, o nulo si todavía no se comprobó.</param>
/// <param name="SessionCheckedAtUtc">Momento de la última comprobación de la sesión, en UTC.</param>
/// <param name="StoredPassword">
/// Contraseña guardada descifrada en memoria para el campo Contraseña de Configuración (§2.9.3 r6, spec
/// 0.33); nula si no hay secreto o no se descifra en este perfil de Windows.
/// </param>
/// <param name="Cc">
/// Copia visible configurada (§2.9.3 r7, spec 0.34): una o varias direcciones separadas por <c>;</c> o
/// <c>,</c>; nula o vacía cuando no se agrega copia.
/// </param>
public sealed record EmailSettings(
    string? Account,
    bool HasPassword,
    EmailSessionState? SessionState,
    DateTime? SessionCheckedAtUtc,
    string? StoredPassword = null,
    string? Cc = null)
{
    /// <summary>Sin correo activo: es el estado del primer arranque y el de después de eliminar.</summary>
    public static EmailSettings Empty { get; } = new(null, false, null, null);

    /// <summary>Nunca expone el secreto ni la copia si el registro llega a escribirse en una bitácora o mensaje.</summary>
    public override string ToString() =>
        $"EmailSettings {{ Account = {Account}, HasPassword = {HasPassword}, SessionState = {SessionState}, " +
        $"SessionCheckedAtUtc = {SessionCheckedAtUtc} }}";
}

/// <summary>
/// §2.9.3: lectura y escritura de la tabla <c>EmailConfiguration</c>. La tabla conserva una fila por cada
/// correo que se haya puesto y una sola activa a la vez; la escritura guarda la pareja correo y contraseña
/// con el cifrado DPAPI dentro del almacén, así ningún otro camino puede dejar el secreto en claro.
/// </summary>
public interface IEmailSettingsStore
{
    /// <summary>
    /// Lee el correo activo; el valor es <see cref="EmailSettings.Empty"/> si no hay ninguno. La contraseña
    /// guardada se descifra en memoria para el campo Contraseña de Configuración (§2.9.3 r6, spec 0.33).
    /// </summary>
    Task<ConfigurationReadResult<EmailSettings>> ReadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// §2.9.3 r1, r4 y r5: guarda la pareja correo y contraseña. Cuenta nueva o distinta deja inactiva la
    /// fila activa anterior e inserta una fila nueva; la misma cuenta actualiza su fila y conserva la
    /// contraseña guardada si la nueva viene vacía; la cuenta vacía deja inactiva la fila activa y limpia
    /// el secreto. Una contraseña vacía es válida: la fila queda sin secreto.
    /// </summary>
    /// <param name="account">Correo escrito por el analista; vacío significa "sin correo activo".</param>
    /// <param name="password">Contraseña escrita por el analista; vacía conserva la guardada.</param>
    /// <param name="cc">
    /// Copia visible escrita por el analista (§2.9.3 r7): una o varias direcciones separadas por <c>;</c> o
    /// <c>,</c>; vacía o nula deja la fila sin copia y nunca altera la cuenta ni la contraseña guardadas.
    /// </param>
    Task<ConfigurationWriteResult> WriteAsync(
        string? account,
        string? password,
        string? cc = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// §2.9.3 r3: elimina el correo <b>sin borrar la fila</b>: la marca inactiva y limpia el secreto
    /// cifrado y su fecha, conservando la cuenta para trazabilidad. La pantalla queda vacía.
    /// </summary>
    Task<ConfigurationWriteResult> DeleteAsync(CancellationToken cancellationToken = default);

    /// <summary>Cuántas filas hay: cuántos correos se han puesto en la aplicación (§2.9.3 r3).</summary>
    Task<ConfigurationIntResult> CountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// §2.30 r5: anota el estado de la sesión y el momento en que se comprobó. Sin correo activo no hay
    /// fila que actualizar: el resultado es <see cref="ConfigurationStoreOutcome.InvalidValue"/>.
    /// </summary>
    Task<ConfigurationWriteResult> UpdateSessionStateAsync(
        EmailSessionState state,
        DateTime checkedAtUtc,
        CancellationToken cancellationToken = default);
}
