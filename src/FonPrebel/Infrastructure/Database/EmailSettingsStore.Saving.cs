using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Infrastructure.Database;

/// <summary>
/// §2.9.3 r1, r4 y r5 (spec 0.31): la escritura de la pareja correo y contraseña. Vive en su propio archivo
/// para respetar el límite de líneas de S2.
/// </summary>
/// <remarks>
/// <para>La semántica es la del apartado 2.9.3:</para>
/// <list type="bullet">
///   <item>Cuenta nueva o distinta de la activa: la fila activa anterior queda inactiva (sin secreto, para no
///   dejar contraseñas huérfanas) y se inserta una fila nueva con la contraseña cifrada si se escribió.</item>
///   <item>La misma cuenta que la activa: se actualiza esa fila; si la contraseña viene vacía se conserva la
///   guardada.</item>
///   <item>Cuenta vacía: la fila activa queda inactiva y se limpia la contraseña cifrada.</item>
/// </list>
/// <para>
/// La baja de la fila anterior y el alta de la nueva van en una transacción y en dos escrituras: así el
/// índice único filtrado <c>IsActive = 1</c> nunca ve dos filas activas al mismo tiempo.
/// </para>
/// </remarks>
public sealed partial class EmailSettingsStore
{
    public async Task<ConfigurationWriteResult> WriteAsync(
        string? account,
        string? password,
        string? cc = null,
        CancellationToken cancellationToken = default)
    {
        string? normalizedAccount = Normalize(account);
        string? normalizedCc = Normalize(cc);

        try
        {
            await using AppDbContext context = await _contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);

            EmailConfiguration? active = await context.EmailConfigurations
                .SingleOrDefaultAsync(row => row.IsActive, cancellationToken)
                .ConfigureAwait(false);

            DateTime now = DateTime.UtcNow;

            if (normalizedAccount is null)
            {
                return await DeactivateAsync(context, active, now, cancellationToken).ConfigureAwait(false);
            }

            byte[]? cipher = null;
            if (!string.IsNullOrWhiteSpace(password))
            {
                CredentialResult<byte[]> protectedSecret = _credentialProvider.Protect(password);

                if (!protectedSecret.Succeeded)
                {
                    _logger.LogError("No se pudo cifrar la contraseña del correo: no se guardó nada.");

                    return ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.InvalidValue);
                }

                cipher = protectedSecret.Value;
            }

            if (active is not null
                && string.Equals(active.Account, normalizedAccount, StringComparison.OrdinalIgnoreCase))
            {
                // La misma cuenta: se actualiza su fila. La contraseña vacía conserva la guardada (§2.9.3 r1).
                if (cipher is not null)
                {
                    active.PasswordCipher = cipher;
                    active.PasswordUpdatedAtUtc = now;

                    // El veredicto de sesión guardado era del secreto anterior: con la contraseña nueva la
                    // sesión queda sin comprobar hasta el próximo intento, que valida lo recién guardado.
                    active.SessionState = null;
                    active.SessionCheckedAtUtc = null;
                }

                active.Account = normalizedAccount;
                active.Cc = normalizedCc;
                active.UpdatedAtUtc = now;

                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                return ConfigurationWriteResult.Success;
            }

            await using IDbContextTransaction transaction = await context.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            if (active is not null)
            {
                MarkInactive(active, now);
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            context.EmailConfigurations.Add(new EmailConfiguration
            {
                Account = normalizedAccount,
                Cc = normalizedCc,
                IsActive = true,
                PasswordCipher = cipher,
                PasswordUpdatedAtUtc = cipher is null ? null : now,
                UpdatedAtUtc = now,
            });

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

            _logger.LogInformation(
                "Correo guardado como activo en la base local; la fila anterior quedó inactiva si existía.");

            return ConfigurationWriteResult.Success;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(
                exception,
                "No se pudo guardar el correo: la base local no está accesible o no está migrada. No se modificó nada.");

            return ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.StorageUnavailable);
        }
    }

    private async Task<ConfigurationWriteResult> DeactivateAsync(
        AppDbContext context,
        EmailConfiguration? active,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (active is null)
        {
            return ConfigurationWriteResult.Success;
        }

        MarkInactive(active, now);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("La cuenta se guardó vacía: el correo activo quedó inactivo y sin secreto.");

        return ConfigurationWriteResult.Success;
    }

    /// <summary>
    /// Deja la fila inactiva y le quita el secreto cifrado y su fecha. La cuenta se conserva para que la
    /// trazabilidad de cuántos correos se pusieron siga teniendo sentido (§2.9.3 r3 y r4).
    /// </summary>
    private static void MarkInactive(EmailConfiguration row, DateTime now)
    {
        row.IsActive = false;
        row.Cc = null;
        row.PasswordCipher = null;
        row.PasswordUpdatedAtUtc = null;
        row.UpdatedAtUtc = now;
    }

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
