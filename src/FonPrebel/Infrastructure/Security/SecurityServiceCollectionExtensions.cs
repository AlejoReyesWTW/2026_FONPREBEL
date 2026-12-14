using FonPrebel.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace FonPrebel.Infrastructure.Security;

/// <summary>
/// Registro de las credenciales cifradas (S7 y §2.9.3): el proveedor DPAPI y el servicio de la credencial de
/// correo. Ambos son sin estado entre operaciones —cada llamada abre su propio contexto de base—, así que
/// viven como singletons del host, igual que el resto de la infraestructura.
/// </summary>
public static class SecurityServiceCollectionExtensions
{
    /// <summary>Registra el proveedor DPAPI y el servicio de la credencial de correo.</summary>
    /// <remarks>
    /// El servicio delega las escrituras en <see cref="IEmailSettingsStore"/>, que registra
    /// <c>AddFonPrebelConfiguration</c>: el contenedor resuelve los dos sin importar el orden del registro.
    /// El validador remoto (§2.10.1 paso 2) sigue declarado pero sin implementación ni registro: el
    /// mecanismo de ingreso lo resuelve Playwright con Edge y Outlook web (§2.30) y esta tarea no lo toca.
    /// </remarks>
    public static IServiceCollection AddFonPrebelSecurity(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ICredentialProvider, DpapiCredentialProvider>();
        services.AddSingleton<IEmailCredentialService, EmailCredentialService>();

        return services;
    }
}
