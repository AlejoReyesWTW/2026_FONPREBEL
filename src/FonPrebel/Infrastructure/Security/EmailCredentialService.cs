using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Infrastructure.Security;

/// <summary>
/// §2.9.3 y §2.30 r3 (spec 0.31): credencial de correo. Lee el login activo descifrando la contraseña en
/// memoria para el motor de envío (T12) y delega las escrituras en <see cref="IEmailSettingsStore"/>, que es
/// el único camino que guarda la pareja correo y contraseña con el cifrado DPAPI y hace cumplir la regla de
/// un solo correo activo.
/// </summary>
/// <remarks>
/// La contraseña en claro nunca sale de esta clase hacia la pantalla ni se registra en las bitácoras: el
/// único resultado que la transporta es <see cref="EmailLoginResult"/> y sólo cuando el descifrado funcionó.
/// Las escrituras viven en <c>EmailCredentialService.Registration.cs</c> para respetar el límite de líneas
/// de S2.
/// </remarks>
public sealed partial class EmailCredentialService : IEmailCredentialService
{
    private readonly IEmailSettingsStore _settingsStore;
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICredentialProvider _credentialProvider;
    private readonly ILogger<EmailCredentialService> _logger;

    public EmailCredentialService(
        IEmailSettingsStore settingsStore,
        IDbContextFactory<AppDbContext> contextFactory,
        ICredentialProvider credentialProvider,
        ILogger<EmailCredentialService> logger)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(credentialProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _settingsStore = settingsStore;
        _contextFactory = contextFactory;
        _credentialProvider = credentialProvider;
        _logger = logger;
    }

    public async Task<EmailLoginResult> ReadActiveLoginAsync(CancellationToken cancellationToken = default)
    {
        EmailConfiguration? active;

        try
        {
            active = await FindActiveAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(
                exception,
                "No se pudo leer el correo activo: la base local no está accesible o no está migrada.");

            return new EmailLoginResult(EmailLoginOutcome.NotConfigured, null, null);
        }

        if (active is null || string.IsNullOrWhiteSpace(active.Account))
        {
            _logger.LogWarning("No hay un correo activo configurado: el login de Outlook no se puede usar todavía.");

            return new EmailLoginResult(EmailLoginOutcome.NotConfigured, null, null);
        }

        if (active.PasswordCipher is not { Length: > 0 } cipher)
        {
            _logger.LogWarning("El correo activo no tiene contraseña guardada: hay que escribirla en Configuración.");

            return new EmailLoginResult(EmailLoginOutcome.NotConfigured, active.Account, null);
        }

        CredentialResult<string> secret = _credentialProvider.Unprotect(cipher);

        if (!secret.Succeeded)
        {
            _logger.LogWarning(
                "La contraseña del correo activo no se puede descifrar en este perfil de Windows: hay que volver a escribirla.");

            return new EmailLoginResult(EmailLoginOutcome.NotRecoverable, active.Account, null);
        }

        _logger.LogDebug("Login del correo activo listo para el motor de envío; la contraseña no se registra.");

        return new EmailLoginResult(EmailLoginOutcome.Ready, active.Account, secret.Value);
    }

    /// <summary>Lee la fila activa con su secreto cifrado; es el único lugar que lee esa columna.</summary>
    private async Task<EmailConfiguration?> FindActiveAsync(CancellationToken cancellationToken)
    {
        await using AppDbContext context = await _contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        return await context.EmailConfigurations
            .AsNoTracking()
            .SingleOrDefaultAsync(configuration => configuration.IsActive, cancellationToken)
            .ConfigureAwait(false);
    }
}
