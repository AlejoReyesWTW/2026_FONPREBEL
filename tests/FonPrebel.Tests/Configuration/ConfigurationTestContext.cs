using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Security;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Config;
using Microsoft.Extensions.Logging.Abstractions;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// Arma la configuración completa sobre una base temporal (sin tocar <c>%LOCALAPPDATA%</c>) y ofrece los
/// valores válidos de prueba, incluidos archivos y carpetas reales dentro del directorio temporal.
/// </summary>
internal sealed class ConfigurationTestContext : IDisposable
{
    public ConfigurationTestContext(TimeSpan? minimumIndicatorDuration = null)
    {
        Database = new TestDatabase();
        Database.Migrate();

        ConfigurationStore = new AppConfigurationStore(Database.Factory, NullLogger<AppConfigurationStore>.Instance);
        EmailStore = new EmailSettingsStore(
            Database.Factory,
            new DpapiCredentialProvider(),
            NullLogger<EmailSettingsStore>.Instance);
        CredentialService = new EmailCredentialService(
            EmailStore,
            Database.Factory,
            new DpapiCredentialProvider(),
            NullLogger<EmailCredentialService>.Instance);
        Gate = new ConfigurationReadinessGate();
        Monitor = new FakeConnectionMonitor();
        ConfirmationDialog = new FakeConfirmationDialog();

        // Los contadores envuelven a los almacenes reales: la pantalla escribe contra SQLite y la prueba
        // observa si hubo escritura sin mirar las tablas por dentro (§2.9.2 r11).
        ConfigurationWrites = new CountingConfigurationStore(ConfigurationStore);
        EmailWrites = new CountingEmailSettingsStore(EmailStore);

        // S162 (spec 0.57, §2.29): el punto único de la ruta de la bitácora, cableado como lo hace la aplicación
        // (AddFonPrebelLogging): lee la carpeta de salida configurada del almacén —la vuelve a leer en cada consulta,
        // sin caché de prueba— y queda conectado como fuente de AppPaths, de modo que la ruta mostrada en pantalla
        // es exactamente la que la bitácora usa de verdad.
        LogPaths = new LogPathProvider(
            Database.Paths.Root,
            Database.Paths.SalidaDirectory,
            ConfigurationWrites,
            TimeSpan.Zero);
        Database.Paths.OutputFolderSource = LogPaths.ConfiguredOutputFolder;

        Settings = new SettingsViewModel(
            ConfigurationWrites,
            EmailWrites,
            Gate,
            Monitor,
            ConfirmationDialog,
            new FonPrebel.Infrastructure.Excel.OpenXmlWorkbookReader(),
            LogPaths,
            NullLogger<SettingsViewModel>.Instance,
            minimumIndicatorDuration ?? TimeSpan.Zero);

        Execution = new ExecutionViewModel(Gate);

        string root = Database.Paths.Root;

        // §2.9.1 (versión 0.16) y S36: los dos insumos tienen su ruta propia en la tarjeta de lectura y
        // completado, y la carpeta de salida es el campo opcional de la tarjeta «Salida».
        ConsolidadoInputFile = Path.Combine(root, "insumo-base.xlsx");
        PlanillaInputFile = Path.Combine(root, "insumo-planilla.xlsx");
        OutputFolder = Path.Combine(root, "salida");
        ReportsFolder = Path.Combine(root, "informes");

        File.WriteAllText(ConsolidadoInputFile, "consolidado de entrada");
        File.WriteAllText(PlanillaInputFile, "planilla de entrada");
        Directory.CreateDirectory(OutputFolder);
        Directory.CreateDirectory(ReportsFolder);
    }

    public TestDatabase Database { get; }

    public AppConfigurationStore ConfigurationStore { get; }

    public EmailSettingsStore EmailStore { get; }

    public EmailCredentialService CredentialService { get; }

    public ConfigurationReadinessGate Gate { get; }

    public FakeConnectionMonitor Monitor { get; }

    /// <summary>Diálogo modal de prueba; por defecto confirma y registra cada aviso (§2.9.2 r12).</summary>
    public FakeConfirmationDialog ConfirmationDialog { get; }

    /// <summary>Almacén de parámetros generales que cuenta las escrituras de la pantalla.</summary>
    public CountingConfigurationStore ConfigurationWrites { get; }

    /// <summary>Almacén de correo que cuenta las escrituras de la pantalla.</summary>
    public CountingEmailSettingsStore EmailWrites { get; }

    /// <summary>Escrituras pedidas al almacén desde que arrancó la prueba.</summary>
    public int WriteCount => ConfigurationWrites.WriteCount + EmailWrites.WriteCount;

    public SettingsViewModel Settings { get; }

    /// <summary>
    /// S162: el proveedor de la ruta de la bitácora de este contexto —la misma instancia que recibe la pantalla—,
    /// para que la prueba compare contra el punto único y no contra una regla reimplementada.
    /// </summary>
    public LogPathProvider LogPaths { get; }

    public ExecutionViewModel Execution { get; }

    /// <summary>Archivo real del Consolidado 1, el insumo que se lee y no se modifica (§2.9.1).</summary>
    public string ConsolidadoInputFile { get; }

    /// <summary>Archivo real del Consolidado 2, el insumo que se llena y se sobrescribe (§2.9.1).</summary>
    public string PlanillaInputFile { get; }

    /// <summary>Carpeta real de salida, el campo opcional de la tarjeta «Salida» (S34).</summary>
    public string OutputFolder { get; }

    /// <summary>Carpeta real de informes, el campo opcional de la sección de salida (S158).</summary>
    public string ReportsFolder { get; }

    /// <summary>Carga la pantalla de configuración como lo hace el arranque de la aplicación.</summary>
    public Task LoadAsync() => Settings.LoadAsync();

    /// <summary>
    /// Deja un correo activo guardado en la base, con su contraseña cifrada cuando se indica. Se llama antes de
    /// <see cref="LoadAsync"/>: la pantalla lee el correo activo al cargar.
    /// </summary>
    /// <param name="account">Correo activo.</param>
    /// <param name="secret">Contraseña ficticia de prueba; nula o vacía deja la fila sin secreto.</param>
    /// <param name="cc">Copia (CC) opcional de prueba.</param>
    public async Task SeedActiveEmailAsync(string account, string? secret = null, string? cc = null)
    {
        ConfigurationWriteResult result = await EmailStore.WriteAsync(account, secret, cc);

        Assert.True(result.Succeeded, "El correo de prueba debe guardarse en la base temporal.");
    }

    /// <summary>
    /// Escribe en los campos una configuración completa de prueba. Los obligatorios son sólo la BASE y la
    /// PLANILLA (S42, A50); el correo, el proxy y la carpeta de PDFs son opcionales y se completan para que
    /// los flujos que necesitan valores válidos escritos los tengan.
    /// </summary>
    public void FillValidValues()
    {
        Settings.Email.Account.Value = "seguros.fonprebel@ejemplo.test";
        Settings.Email.Password.Value = "contrasena-de-prueba";

        Settings.Proxy.IsProxyEnabled = false;

        // §2.9.1 (versión 0.16): sin las dos rutas de insumo la configuración no alcanza para operar, así
        // que una configuración completa también las completa.
        Settings.Fill.ConsolidadoFile.Value = ConsolidadoInputFile;
        Settings.Fill.PlanillaFile.Value = PlanillaInputFile;

        // S34: la carpeta de salida es opcional; se completa para tener un valor válido escrito.
        Settings.Output.Folder.Value = OutputFolder;

        // S158: la ruta de informes también es opcional; se completa para tener un valor válido escrito.
        Settings.Output.Reports.Value = ReportsFolder;

        Settings.Intervals.AutoCheckMinutes.Value = "2";
    }

    /// <summary>
    /// Inserta una fila heredada directamente en la tabla, sin pasar por las claves registradas: así se simula
    /// una base existente que conserva datos viejos de SharePoint después de la versión 0.32.
    /// </summary>
    public async Task SeedLegacyRowAsync(string key, string value)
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

    /// <summary>Deja la configuración completa, válida y guardada.</summary>
    public async Task FillAndSaveAsync()
    {
        FillValidValues();

        bool saved = await Settings.SaveAsync();

        Assert.True(saved, "La configuración de prueba debe guardarse sin errores.");
    }

    public void Dispose() => Database.Dispose();
}
