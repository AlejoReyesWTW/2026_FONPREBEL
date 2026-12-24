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
/// §2.9.3 r6 (spec 0.73, S180) y §2.10: la contraseña guardada ya no se muestra en Configuración —el campo
/// se retiró de la pantalla—, se conserva en la base al guardar y jamás se escribe en la bitácora ni en un
/// mensaje de error.
/// </summary>
public sealed class EmailSavedPasswordLogTests
{
    private const string Account = "seguros.fonprebel@ejemplo.test";
    private const string StoredSecret = "contrasena-de-prueba";

    [Fact]
    public async Task Loading_and_saving_the_screen_without_a_password_field_keeps_the_secret_out_of_the_log()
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
            Assert.DoesNotContain(
                settings.AllFields,
                field => field.Label.Contains("Contrase", StringComparison.Ordinal));

            // Guardar sin campo de contrasena conserva el secreto guardado, sin escribirlo nunca.
            settings.Output.Folder.Value = temp.Path;
            Assert.True(await settings.SaveAsync());
            Assert.True((await emailStore.ReadAsync()).Value!.HasPassword);
        }
        finally
        {
            Log.Logger = previousLogger;
            logger.Dispose();
        }

        string executionLog = File.ReadAllText(paths.ExecutionLogPath(today));

        Assert.Contains("Configuración", executionLog, StringComparison.Ordinal);
        Assert.DoesNotContain(StoredSecret, executionLog, StringComparison.Ordinal);

        foreach (string file in Directory.GetFiles(paths.LogsDirectory, "*", SearchOption.AllDirectories))
        {
            string content = File.ReadAllText(file);

            Assert.DoesNotContain(StoredSecret, content, StringComparison.Ordinal);
        }
    }
}
