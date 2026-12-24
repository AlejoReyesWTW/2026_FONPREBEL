using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Security;
using FonPrebel.Infrastructure.Email;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Tests.Outlook;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Connections;

/// <summary>
/// Base temporal con los almacenes reales de configuración y una carpeta propia que hace de "servidor de
/// archivos". Ninguna prueba toca <c>%LOCALAPPDATA%</c> ni el servidor real: las rutas se configuran en
/// la base temporal, igual que lo haría el analista desde la pantalla.
/// </summary>
internal sealed class ConnectionProbeTestContext : IDisposable
{
    public ConnectionProbeTestContext()
    {
        Database = new TestDatabase();
        Database.Migrate();

        ConfigurationStore = new AppConfigurationStore(Database.Factory, NullLogger<AppConfigurationStore>.Instance);
        EmailStore = new EmailSettingsStore(
            Database.Factory,
            new DpapiCredentialProvider(),
            NullLogger<EmailSettingsStore>.Instance);

        Root = Path.Combine(Database.Paths.Root, "servidor");
        Directory.CreateDirectory(Root);
    }

    public TestDatabase Database { get; }

    public AppConfigurationStore ConfigurationStore { get; }

    public EmailSettingsStore EmailStore { get; }

    /// <summary>Carpeta raíz que representa el servidor de archivos de la prueba.</summary>
    public string Root { get; }

    public FileServerConnectionProbe CreateFileProbe() => new(ConfigurationStore);

    public EmailConnectionProbe CreateEmailProbe(
        IEmailConnectionCheck? check = null,
        IOutlookProfileLock? profile = null,
        FakeOutlookSessionService? session = null) =>
        new(
            EmailStore,
            check ?? new OutlookSessionConnectionCheck(
                ConfigurationStore));

    /// <summary>Crea un archivo real dentro de la raíz y devuelve su ruta.</summary>
    public string CreateFile(string name)
    {
        string path = Path.Combine(Root, name);
        File.WriteAllText(path, "contenido de prueba");

        return path;
    }

    /// <summary>Crea una carpeta real dentro de la raíz y devuelve su ruta.</summary>
    public string CreateFolder(string name)
    {
        string path = Path.Combine(Root, name);
        Directory.CreateDirectory(path);

        return path;
    }

    /// <summary>Ruta que no existe: sirve para comprobar el estado rojo.</summary>
    public string MissingPath(string name) => Path.Combine(Root, name);

    public async Task SetRouteAsync(string key, string? value)
    {
        ConfigurationWriteResult result = await ConfigurationStore.WriteTextAsync(key, value);

        Assert.True(result.Succeeded, $"La ruta {key} debe guardarse en la base temporal.");
    }

    /// <summary>
    /// Inserta una fila heredada directamente en la tabla, sin pasar por las claves registradas: así se simula
    /// una base existente que conserva datos viejos de SharePoint después de la versión 0.32.
    /// </summary>
    public async Task SetLegacyRowAsync(string key, string value)
    {
        using AppDbContext context = Database.CreateContext();

        context.AppConfigurations.Add(new AppConfiguration
        {
            Key = key,
            Value = value,
            UpdatedAtUtc = DateTime.UtcNow,
        });
        await context.SaveChangesAsync();
    }

    /// <summary>Deja un correo activo guardado, como después de guardar la tarjeta «Correo y credenciales».</summary>
    public async Task SetEmailAsync(string? account, string? secret = null)
    {
        ConfigurationWriteResult result = await EmailStore.WriteAsync(account, secret);

        Assert.True(result.Succeeded, "La configuración de correo debe guardarse en la base temporal.");
    }

    /// <summary>S174: deja el estado de la sesión guardado, como lo deja el motor al enviar o al reingresar.</summary>
    public async Task SetSessionStateAsync(EmailSessionState state)
    {
        EmailCredentialService credentials = new(
            EmailStore,
            Database.Factory,
            new DpapiCredentialProvider(),
            NullLogger<EmailCredentialService>.Instance);

        ConfigurationWriteResult result = await credentials.UpdateSessionStateAsync(state, DateTime.UtcNow);

        Assert.True(result.Succeeded, "El estado de la sesión debe guardarse en la base temporal.");
    }

    public async Task SetAutoCheckMinutesAsync(int? minutes)
    {
        ConfigurationWriteResult result = await ConfigurationStore.WriteIntAsync(
            AppConfigurationKeys.AutoCheckMinutes,
            minutes);

        Assert.True(result.Succeeded, "El intervalo de verificación debe guardarse en la base temporal.");
    }

    public async Task SetAutoCheckEnabledAsync(bool? enabled)
    {
        ConfigurationWriteResult result = await ConfigurationStore.WriteBoolAsync(
            AppConfigurationKeys.AutoCheckEnabled,
            enabled);

        Assert.True(result.Succeeded, "El interruptor de verificación automática debe guardarse en la base temporal.");
    }

    public void Dispose() => Database.Dispose();
}
