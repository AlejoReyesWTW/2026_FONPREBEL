using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Infrastructure.Database;

/// <summary>
/// §2.9.3 (spec 0.31): almacén de la tabla <c>EmailConfiguration</c>. La tabla conserva una fila por cada
/// correo que se haya puesto —trazabilidad de cuántos correos se configuraron— y una sola activa a la vez,
/// que además del almacén garantiza el índice único filtrado <c>IsActive = 1</c>.
/// </summary>
/// <remarks>
/// Las escrituras viven en <c>EmailSettingsStore.Saving.cs</c> para respetar el límite de líneas de S2. La
/// contraseña se cifra con DPAPI dentro del almacén y nunca se registra en las bitácoras; al leer, se
/// descifra en memoria para el campo Contraseña de Configuración (§2.9.3 r6, spec 0.33).
/// </remarks>
public sealed partial class EmailSettingsStore : IEmailSettingsStore
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICredentialProvider _credentialProvider;
    private readonly ILogger<EmailSettingsStore> _logger;

    public EmailSettingsStore(
        IDbContextFactory<AppDbContext> contextFactory,
        ICredentialProvider credentialProvider,
        ILogger<EmailSettingsStore> logger)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(credentialProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _contextFactory = contextFactory;
        _credentialProvider = credentialProvider;
        _logger = logger;
    }

    public async Task<ConfigurationReadResult<EmailSettings>> ReadAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using AppDbContext context = await _contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);

            var row = await context.EmailConfigurations
                .AsNoTracking()
                .Where(configuration => configuration.IsActive)
                .Select(configuration => new
                {
                    configuration.Account,
                    configuration.Cc,
                    configuration.PasswordCipher,
                    configuration.SessionState,
                    configuration.SessionCheckedAtUtc,
                })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (row is null)
            {
                return ConfigurationReadResult<EmailSettings>.Ok(EmailSettings.Empty);
            }

            // §2.9.3 r6 (spec 0.33): la contraseña guardada se descifra en memoria para que el campo de
            // Configuración la muestre enmascarada. Nunca se registra en la bitácora.
            bool hasPassword = row.PasswordCipher is { Length: > 0 };
            string? storedPassword = null;

            if (hasPassword)
            {
                CredentialResult<string> secret = _credentialProvider.Unprotect(row.PasswordCipher!);

                if (secret.Succeeded)
                {
                    storedPassword = secret.Value;
                }
                else
                {
                    _logger.LogWarning(
                        "La contraseña del correo activo no se puede descifrar en este perfil de Windows: hay que volver a escribirla.");
                }
            }

            return ConfigurationReadResult<EmailSettings>.Ok(new EmailSettings(
                row.Account,
                hasPassword,
                row.SessionState,
                row.SessionCheckedAtUtc,
                storedPassword,
                row.Cc));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(
                exception,
                "No se pudo leer el correo activo: la base local no está accesible o no está migrada.");

            return ConfigurationReadResult<EmailSettings>.Failed(ConfigurationStoreOutcome.StorageUnavailable);
        }
    }

    public async Task<ConfigurationWriteResult> DeleteAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using AppDbContext context = await _contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);

            EmailConfiguration? active = await context.EmailConfigurations
                .SingleOrDefaultAsync(row => row.IsActive, cancellationToken)
                .ConfigureAwait(false);

            if (active is null)
            {
                return ConfigurationWriteResult.Success;
            }

            // No se borra la fila: queda inactiva, con su cuenta y sin secreto (§2.9.3 r3).
            MarkInactive(active, DateTime.UtcNow);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            _logger.LogInformation("Correo eliminado: la fila quedó inactiva en la base local y sin secreto.");

            return ConfigurationWriteResult.Success;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(
                exception,
                "No se pudo eliminar el correo: la base local no está accesible o no está migrada. No se modificó nada.");

            return ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.StorageUnavailable);
        }
    }

    public async Task<ConfigurationIntResult> CountAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using AppDbContext context = await _contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);

            int count = await context.EmailConfigurations
                .CountAsync(cancellationToken)
                .ConfigureAwait(false);

            return ConfigurationIntResult.Ok(count);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(
                exception,
                "No se pudo contar los correos guardados: la base local no está accesible o no está migrada.");

            return ConfigurationIntResult.Failed(ConfigurationStoreOutcome.StorageUnavailable);
        }
    }

    public async Task<ConfigurationWriteResult> UpdateSessionStateAsync(
        EmailSessionState state,
        DateTime checkedAtUtc,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using AppDbContext context = await _contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);

            EmailConfiguration? active = await context.EmailConfigurations
                .SingleOrDefaultAsync(row => row.IsActive, cancellationToken)
                .ConfigureAwait(false);

            if (active is null)
            {
                _logger.LogWarning(
                    "No se pudo anotar el estado de la sesión: no hay un correo activo en la base local.");

                return ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.InvalidValue);
            }

            active.SessionState = state;
            active.SessionCheckedAtUtc = checkedAtUtc.ToUniversalTime();
            active.UpdatedAtUtc = DateTime.UtcNow;

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            _logger.LogInformation("Estado de la sesión del correo anotado en la base local: {Estado}", state);

            return ConfigurationWriteResult.Success;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(
                exception,
                "No se pudo anotar el estado de la sesión del correo: la base local no está accesible o no está migrada.");

            return ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.StorageUnavailable);
        }
    }
}
