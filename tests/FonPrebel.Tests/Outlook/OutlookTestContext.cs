using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Serilog;

namespace FonPrebel.Tests.Outlook;

/// <summary>
/// Base SQLite temporal, bitácoras reales en carpeta temporal y credencial cifrada con DPAPI: el motor de
/// sesión se prueba por su superficie pública con el doble del navegador, sin abrir Edge ni tocar
/// <c>%LOCALAPPDATA%</c>. Las bitácoras son las de verdad (<c>ejecucion.log</c> y <c>errores.log</c>) para
/// comprobar lo que el analista va a leer (§2.29).
/// </summary>
internal sealed class OutlookTestContext : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly TempDirectory _logs = new();
    private readonly Serilog.Core.Logger _serilog;
    private readonly ILoggerFactory _loggerFactory;

    public OutlookTestContext()
    {
        _database.Migrate();
        Paths = new AppPaths(_logs.Path);
        _serilog = FonPrebelLogging.CreateConfiguration(Paths).CreateLogger();
        _loggerFactory = LoggerFactory.Create(builder => builder.AddSerilog(_serilog, dispose: false));

        DpapiCredentialProvider credentialProvider = new();

        Store = new EmailSettingsStore(
            _database.Factory,
            credentialProvider,
            _loggerFactory.CreateLogger<EmailSettingsStore>());
        Credentials = new EmailCredentialService(
            Store,
            _database.Factory,
            credentialProvider,
            _loggerFactory.CreateLogger<EmailCredentialService>());

        Browsers = new FakeOutlookBrowserFactory(Browser);
        ConfigurationStore = new AppConfigurationStore(_database.Factory, NullLogger<AppConfigurationStore>.Instance);
        Service = new OutlookSessionService(
            Credentials,
            ConfigurationStore,
            Browsers,
            confirmationDialog: null,
            _loggerFactory.CreateLogger<OutlookSessionService>());
    }

    /// <summary>Raíz temporal de las bitácoras de esta prueba.</summary>
    public AppPaths Paths { get; }

    /// <summary>Almacén real de la tarjeta «Correo y credenciales».</summary>
    public EmailSettingsStore Store { get; }

    /// <summary>Servicio real de credenciales: cifra y descifra con DPAPI en el perfil de la prueba.</summary>
    public EmailCredentialService Credentials { get; }

    /// <summary>Almacén de la configuración local: acá vive la cuenta registrada de la sesión (S166).</summary>
    public AppConfigurationStore ConfigurationStore { get; }

    /// <summary>Doble del navegador que recibe el motor.</summary>
    public FakeOutlookBrowser Browser { get; } = new();

    /// <summary>Fábrica de mentira que entrega <see cref="Browser"/>.</summary>
    public FakeOutlookBrowserFactory Browsers { get; }

    /// <summary>Motor de sesión bajo prueba.</summary>
    public OutlookSessionService Service { get; }

    /// <summary>Motor de sesión con otro navegador (T23: el doble que expone el diagnóstico opcional).</summary>
    public OutlookSessionService ServiceFor(IOutlookBrowser browser) =>
        new(
            Credentials,
            ConfigurationStore,
            new FixedBrowserFactory(browser),
            confirmationDialog: null,
            _loggerFactory.CreateLogger<OutlookSessionService>());

    /// <summary>
    /// S180 (spec 0.73): motor de sesión con otro navegador y con el diálogo modal de confirmación que la
    /// prueba fija —el que pregunta antes de abrir la ventana del camino manual—.
    /// </summary>
    public OutlookSessionService ServiceFor(IOutlookBrowser browser, IConfirmationDialog confirmationDialog) =>
        new(
            Credentials,
            ConfigurationStore,
            new FixedBrowserFactory(browser),
            confirmationDialog,
            _loggerFactory.CreateLogger<OutlookSessionService>());

    /// <summary>
    /// S166: deja registrada la cuenta con la que la app inició sesión la última vez, como la deja el
    /// registro tras un ingreso con éxito.
    /// </summary>
    public async Task WriteRegisteredSessionAccountAsync(string? account)
    {
        ConfigurationWriteResult result = await ConfigurationStore.WriteTextAsync(AppConfigurationKeys.SessionAccount, account);

        Assert.True(result.Succeeded, "La cuenta registrada de la sesión debe escribirse en la base temporal.");
    }

    /// <summary>S166: lee la cuenta registrada de la sesión; nula cuando no hay ninguna.</summary>
    public async Task<string?> ReadRegisteredSessionAccountAsync()
    {
        ConfigurationReadResult<string> read = await ConfigurationStore.ReadTextAsync(AppConfigurationKeys.SessionAccount);

        Assert.True(read.Succeeded, "La cuenta registrada de la sesión debe poder leerse de la base temporal.");

        return read.Value;
    }

    /// <summary>
    /// S169 (spec 0.63): deja la marca de perfil de Edge inicializado, como la deja la app cuando el
    /// primer arranque terminó bien: el camino de recuperación visible ya no corresponde.
    /// </summary>
    public async Task WriteInitializedMarkAsync()
    {
        ConfigurationWriteResult result = await ConfigurationStore.WriteTextAsync(AppConfigurationKeys.ProfileInitialized, "true");

        Assert.True(result.Succeeded, "La marca de perfil inicializado debe escribirse en la base temporal.");
    }

    private DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    /// <summary>Deja un correo activo guardado como lo deja la tarjeta «Correo y credenciales».</summary>
    public async Task SetEmailAsync(string account, string? password)
    {
        ConfigurationWriteResult result = await Store.WriteAsync(account, password);

        Assert.True(result.Succeeded, "El correo de la prueba debe guardarse en la base temporal.");
    }

    /// <summary>Lee el correo activo tal como quedó en la base local.</summary>
    public async Task<EmailSettings> ReadEmailAsync()
    {
        ConfigurationReadResult<EmailSettings> read = await Store.ReadAsync();

        Assert.True(read.Succeeded, "El correo activo debe poder leerse de la base temporal.");

        return read.Value!;
    }

    /// <summary>Líneas de <c>ejecucion.log</c> del día, con el mismo lector que usa la pantalla Logs.</summary>
    public string[] ExecutionLogLines() => [.. LogFileReader.ReadLastLines(Paths.ExecutionLogPath(Today), 200)];

    /// <summary>Líneas de <c>errores.log</c> del día.</summary>
    public string[] ErrorLogLines() => [.. LogFileReader.ReadLastLines(Paths.ErrorLogPath(Today), 200)];

    /// <summary>Líneas de <c>inconsistencias.log</c> del día.</summary>
    public string[] InconsistencyLogLines() => [.. LogFileReader.ReadLastLines(Paths.InconsistencyLogPath(Today), 200)];

    public void Dispose()
    {
        _loggerFactory.Dispose();
        _serilog.Dispose();
        _database.Dispose();
        _logs.Dispose();
    }

    private sealed class FixedBrowserFactory : IOutlookBrowserFactory
    {
        private readonly IOutlookBrowser _browser;

        public FixedBrowserFactory(IOutlookBrowser browser)
        {
            _browser = browser;
        }

        public IOutlookBrowser Create() => _browser;
    }
}
