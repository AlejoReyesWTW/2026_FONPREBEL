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
        EmailStore = new EmailSettingsStore(Database.Factory, NullLogger<EmailSettingsStore>.Instance);
        CredentialService = new EmailCredentialService(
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

        Settings = new SettingsViewModel(
            ConfigurationWrites,
            EmailWrites,
            CredentialService,
            Gate,
            Monitor,
            ConfirmationDialog,
            new FonPrebel.Infrastructure.Excel.OpenXmlWorkbookReader(),
            NullLogger<SettingsViewModel>.Instance,
            minimumIndicatorDuration ?? TimeSpan.Zero);

        Execution = new ExecutionViewModel(Gate);

        string root = Database.Paths.Root;

        // §2.9.1 (versión 0.16) y S36: los dos insumos tienen su ruta propia en la tarjeta de lectura y
        // completado, y la carpeta de salida es el campo opcional de la tarjeta «Salida».
        ConsolidadoInputFile = Path.Combine(root, "insumo-base.xlsx");
        PlanillaInputFile = Path.Combine(root, "insumo-planilla.xlsx");
        OutputFolder = Path.Combine(root, "salida");

        File.WriteAllText(ConsolidadoInputFile, "consolidado de entrada");
        File.WriteAllText(PlanillaInputFile, "planilla de entrada");
        Directory.CreateDirectory(OutputFolder);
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

    public ExecutionViewModel Execution { get; }

    /// <summary>Archivo real del Consolidado 1, el insumo que se lee y no se modifica (§2.9.1).</summary>
    public string ConsolidadoInputFile { get; }

    /// <summary>Archivo real del Consolidado 2, el insumo que se llena y se sobrescribe (§2.9.1).</summary>
    public string PlanillaInputFile { get; }

    /// <summary>Carpeta real de salida, el campo opcional de la tarjeta «Salida» (S34).</summary>
    public string OutputFolder { get; }

    /// <summary>Carga la pantalla de configuración como lo hace el arranque de la aplicación.</summary>
    public Task LoadAsync() => Settings.LoadAsync();

    /// <summary>
    /// Deja una credencial de correo guardada y descifrable, como después del alta. Se llama antes de
    /// <see cref="LoadAsync"/>: el estado del secreto sólo se lee al cargar la pantalla.
    /// </summary>
    /// <param name="secret">Contraseña ficticia de prueba.</param>
    public void SeedCredential(string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);

        byte[] cipher = new DpapiCredentialProvider().Protect(secret).Value!;

        using AppDbContext database = Database.CreateContext();
        database.EmailConfigurations.Add(new EmailConfiguration
        {
            Id = 1,
            PasswordCipher = cipher,
            PasswordUpdatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        });
        database.SaveChanges();
    }

    /// <summary>
    /// Deja un contenido cifrado que no se descifra en este perfil (como tras un cambio de perfil de
    /// Windows). Se llama antes de <see cref="LoadAsync"/>.
    /// </summary>
    public void SeedUndecryptableCredential()
    {
        using AppDbContext database = Database.CreateContext();
        database.EmailConfigurations.Add(new EmailConfiguration
        {
            Id = 1,
            PasswordCipher = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 },
            PasswordUpdatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        });
        database.SaveChanges();
    }

    /// <summary>
    /// Escribe en los campos una configuración completa de prueba. Los obligatorios son sólo la BASE y la
    /// PLANILLA (S42, A50); SharePoint, el correo, el proxy y la carpeta de PDFs son opcionales y se completan
    /// para que los flujos que necesitan valores válidos escritos los tengan.
    /// </summary>
    public void FillValidValues()
    {
        Settings.Email.Host.Value = "smtp.ejemplo.test";
        Settings.Email.Port.Value = "587";
        Settings.Email.Security.Value = "StartTls";
        Settings.Email.Sender.Value = "seguros@ejemplo.test";
        Settings.Email.Account.Value = string.Empty;
        Settings.Email.SendTimeout.Value = "30";

        Settings.Proxy.IsProxyEnabled = false;

        // S42 (A50): los datos de acceso a SharePoint son opcionales; se completan sólo para cubrir su
        // persistencia y el guardado con todos los valores escritos.
        Settings.SharePoint.TenantId.Value = "11111111-1111-1111-1111-111111111111";
        Settings.SharePoint.ClientId.Value = "22222222-2222-2222-2222-222222222222";

        // §2.9.1 (versión 0.16): sin las dos rutas de insumo la configuración no alcanza para operar, así
        // que una configuración completa también las completa.
        Settings.Fill.ConsolidadoFile.Value = ConsolidadoInputFile;
        Settings.Fill.PlanillaFile.Value = PlanillaInputFile;

        // S34: la carpeta de salida es opcional; se completa para tener un valor válido escrito.
        Settings.Output.Folder.Value = OutputFolder;

        Settings.Intervals.AutoCheckMinutes.Value = "2";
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
