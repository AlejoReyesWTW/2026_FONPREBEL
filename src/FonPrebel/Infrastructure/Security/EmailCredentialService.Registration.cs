using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Infrastructure.Security;

/// <summary>
/// §2.9.3 (spec 0.31): las operaciones de escritura de la credencial de correo —guardar la pareja correo y
/// contraseña, eliminar el correo sin borrar la fila, contar cuántos correos se han puesto y anotar el
/// estado de la sesión—. Todas delegan en <see cref="IEmailSettingsStore"/> para que la regla de un solo
/// correo activo y el cifrado DPAPI vivan en un único lugar.
/// </summary>
public sealed partial class EmailCredentialService
{
    public Task<ConfigurationWriteResult> SaveAsync(
        string? account,
        string? password,
        CancellationToken cancellationToken = default) =>
        _settingsStore.WriteAsync(account, password, null, cancellationToken);

    public Task<ConfigurationWriteResult> DeleteAsync(CancellationToken cancellationToken = default) =>
        _settingsStore.DeleteAsync(cancellationToken);

    public Task<ConfigurationIntResult> CountAsync(CancellationToken cancellationToken = default) =>
        _settingsStore.CountAsync(cancellationToken);

    public Task<ConfigurationWriteResult> UpdateSessionStateAsync(
        EmailSessionState state,
        DateTime checkedAtUtc,
        CancellationToken cancellationToken = default) =>
        _settingsStore.UpdateSessionStateAsync(state, checkedAtUtc, cancellationToken);
}
