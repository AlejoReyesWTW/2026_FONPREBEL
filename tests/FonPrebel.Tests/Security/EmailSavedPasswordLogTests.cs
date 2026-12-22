using System.IO;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Security;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Configuration;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Extensions.Logging;

namespace FonPrebel.Tests.Security;

/// <summary>
/// §2.9.3 r6 (spec 0.33, S72) y §2.10: la contraseña guardada se lee descifrada para mostrarla enmascarada
/// en Configuración, pero jamás se escribe en la bitácora ni en un mensaje de error.
/// </summary>
public sealed class EmailSavedPasswordLogTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string StoredSecret = "contrasena-de-prueba";
    private const string NewSecret = "contrasena-nueva-de-prueba";

    [Fact]
    public async Task Loading_and_saving_the_screen_never_writes_the_password_to_the_log()
    {
        using TempDirectory temp = new();
        AppPaths paths = new(temp.Path);
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);

        using TestDatabase database = new();
        database.Migrate();

        DpapiCredentialProvider provider = new();
        Logger logger = FonPrebelLogging.CreateConfiguration(paths).CreateLogger();
        Serilog.ILogger previousLogger = Log.Logger;
        Log.Logger = logger;

        try
        {
            using ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddSerilog(logger, dispose: false));
            AppConfigurationStore configurationStore = new(database.Factory, factory.CreateLogger<AppConfigurationStore>());
            EmailSettingsStore emailStore = new(database.Factory, provider, factory.CreateLogger<EmailSettingsStore>());

            // S162: el punto único de la ruta de la bitácora; la prueba no lo lee, sólo compila la pantalla.
            LogPathProvider logPaths = new(paths.Root, paths.SalidaDirectory, configurationStore, TimeSpan.Zero);

            SettingsViewModel settings = new(
                configurationStore,
                emailStore,
                new ConfigurationReadinessGate(),
                new FakeConnectionMonitor(),
                new FakeConfirmationDialog(),
                new OpenXmlWorkbookReader(),
                logPaths,
                factory.CreateLogger<SettingsViewModel>(),
                TimeSpan.Zero);

            Assert.True((await emailStore.WriteAsync(Account, StoredSecret)).Succeeded);

            await settings.LoadAsync();
            Assert.Equal(StoredSecret, settings.Email.Password.Value);

            // Guardar sin tocar la contraseña y luego guardar una contraseña nueva: los dos caminos.
            settings.Output.Folder.Value = temp.Path;
            Assert.True(await settings.SaveAsync());
            Assert.Equal(StoredSecret, settings.Email.Password.Value);

            settings.Email.Password.Value = NewSecret;
            await settings.Email.Password.PendingValidation;
            Assert.True(await settings.SaveAsync());
            Assert.Equal(NewSecret, settings.Email.Password.Value);
        }
        finally
        {
            Log.Logger = previousLogger;
            logger.Dispose();
        }

        string executionLog = File.ReadAllText(paths.ExecutionLogPath(today));

        Assert.Contains("Configuración", executionLog, StringComparison.Ordinal);
        Assert.DoesNotContain(StoredSecret, executionLog, StringComparison.Ordinal);
        Assert.DoesNotContain(NewSecret, executionLog, StringComparison.Ordinal);

        foreach (string file in Directory.GetFiles(paths.LogsDirectory, "*", SearchOption.AllDirectories))
        {
            string content = File.ReadAllText(file);

            Assert.DoesNotContain(StoredSecret, content, StringComparison.Ordinal);
            Assert.DoesNotContain(NewSecret, content, StringComparison.Ordinal);
        }
    }
}
