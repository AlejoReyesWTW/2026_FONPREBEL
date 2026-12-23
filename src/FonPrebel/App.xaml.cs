using System.Windows;
using System.Windows.Threading;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Email;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Outlook;
using FonPrebel.Infrastructure.Security;
using FonPrebel.Presentation.Dialogs;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

// El cableado de la ventana (barra lateral, tema y modo compacto) se verifica con pruebas de interfaz que
// viven en el proyecto de pruebas; el código sigue siendo interno, no parte de la API de la aplicación.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FonPrebel.Tests")]

namespace FonPrebel;

/// <summary>
/// Arranque de la aplicación: el contenedor de dependencias del host arma el grafo de objetos y la
/// ventana principal se resuelve de él. No hay estado global más allá del host y del logger.
/// </summary>
/// <remarks>
/// El tipo base se califica porque <c>FonPrebel.Application</c> es la capa de contratos y, dentro del
/// espacio de nombres <c>FonPrebel</c>, oculta al <c>Application</c> de WPF.
/// </remarks>
public partial class App : System.Windows.Application
{
    private readonly IHost _host;

    /// <summary>
    /// S160 (spec 0.57, §2.29 regla 3): escucha el arranque de cada corrida para copiar la bitácora del día a la
    /// carpeta de respaldos. Vive mientras viva la aplicación y se suelta al salir.
    /// </summary>
    private RunStartLogBackup? _runStartLogBackup;

    public App()
    {
        // S5: la raíz de datos locales se resuelve una vez y se comparte con las bitácoras y las
        // secciones. El constructor sin parámetros usa %LOCALAPPDATA%\FonPrebel.
        AppPaths paths = new();

        _host = Host.CreateDefaultBuilder()
            .ConfigureServices(services =>
            {
                services.AddFonPrebelLogging(paths);
                services.AddFonPrebelDatabase(paths);

                // S160 (spec 0.57, §2.29 regla 3): el respaldo de la bitácora —la copia antes de vaciarla y la copia
                // al empezar cada corrida— usa la misma carpeta «Logs» que la escritura y la lectura.
                services.AddSingleton<ILogBackupService>(provider =>
                    new LogBackupService(provider.GetRequiredService<ILogPathProvider>()));

                // §2.28 regla 12: las rutas locales son el último lugar donde viven los PDFs descartados cuando
                // no hay carpeta de salida, así que la pantalla recibe la misma instancia que las bitácoras.
                services.AddSingleton(paths);

                // S7: la credencial de correo se guarda cifrada con DPAPI y se descifra bajo demanda.
                services.AddFonPrebelSecurity();

                // S6: parámetros en SQLite y el gate que habilita el botón INICIAR (S18).
                services.AddFonPrebelConfiguration();

                // S8 y S20: lotes, ejecuciones, destinatarios, reanudación con huellas y la consulta de sólo
                // lectura que alimenta la sección de Historial (§2.31).
                services.AddFonPrebelBatches();

                // §2.30 (spec 0.31): el envío usa Edge con Outlook web y la sesión vive en un perfil propio dentro
                // de los datos locales de la aplicación. El navegador se pide por su fábrica y Playwright sólo se
                // toca en Infrastructure/Outlook.
                services.AddSingleton<IOutlookBrowserFactory>(provider =>
                    new PlaywrightOutlookBrowserFactory(provider.GetRequiredService<AppPaths>()));
                services.AddSingleton<IOutlookSessionService, OutlookSessionService>();

                // §2.14 y §2.30 (S69): un solo uso del perfil de Edge de Outlook a la vez — la tanda de envío o
                // la comprobación de conexión. La tanda lo toma mientras dura entera.
                services.AddSingleton<IOutlookProfileLock, OutlookProfileLock>();

                // S166 (spec 0.61): el botón «Iniciar sesión de nuevo con la cuenta configurada» de Conexiones
                // toma el arriendo del perfil de Edge y pide la sesión en modo Renew, que descarta la sesión
                // guardada y vuelve a entrar con la cuenta configurada.
                services.AddSingleton<IOutlookSessionRenewal, OutlookSessionRenewal>();
                services.AddSingleton<IEmailSendingService, EmailSendingService>();

                // §2.14: las dos sondas de conexión y su rechequeo automático en segundo plano. El
                // monitor es un IHostedService y arranca con el host, después de las migraciones; cada
                // ciclo vuelve a leer la configuración guardada, así que nunca afirma una conexión que
                // no haya comprobado.
                services.AddSingleton<IConnectionProbe, FileServerConnectionProbe>();

                // §2.14 y §2.30: el rechequeo automático valida el correo de verdad por Edge y Outlook web, igual
                // que el destino de archivos, y la comprobación manual usa el mismo camino. Mientras una tanda de
                // envío tiene tomado el perfil de Edge de Outlook, la sonda lee el estado de la sesión que la base
                // ya guarda (§2.30 r5) para no abrir un segundo Edge sobre el mismo perfil.
                services.AddSingleton<IEmailConnectionCheck, OutlookSessionConnectionCheck>();
                services.AddSingleton<IConnectionProbe>(provider => new EmailConnectionProbe(
                    provider.GetRequiredService<IEmailSettingsStore>(),
                    provider.GetRequiredService<IEmailConnectionCheck>()));
                services.AddSingleton<IConnectionMonitorDelay, SystemConnectionMonitorDelay>();
                services.AddSingleton<ConnectionMonitor>();
                services.AddSingleton<IConnectionMonitor>(provider => provider.GetRequiredService<ConnectionMonitor>());
                services.AddSingleton<IHostedService>(provider => provider.GetRequiredService<ConnectionMonitor>());

                // §2.9.2 r12: la pantalla Configuración necesita un aviso modal antes de persistir una
                // configuración incompleta. El contrato vive en Application y la implementación con WPF acá.
                services.AddSingleton<IConfirmationDialog, MessageBoxConfirmationDialog>();

                // Apartado 2.12 y Anexo H: lectura y escritura de los dos consolidados. La escritura es
                // quirúrgica con OpenXml: la prueba de fidelidad del Anexo H.2 descartó reconstruir el libro.
                services.AddSingleton<IWorkbookReader, FonPrebel.Infrastructure.Excel.OpenXmlWorkbookReader>();

                // §2.24 (spec 0.25): antes de habilitar el play, la BASE y la PLANILLA tienen que poder escribirse y
                // la PLANILLA tiene que llegar vacía. La sonda de escritura es la misma del motor de Excel.
                services.AddSingleton<IStartReadinessProbe>(provider =>
                    new FonPrebel.Infrastructure.Excel.StartReadinessProbe(
                        provider.GetRequiredService<IWorkbookReader>()));
                services.AddSingleton<IPlanillaFillCalculator, FonPrebel.Application.Services.PlanillaFillCalculator>();
                services.AddSingleton<IWorkbookWriter, FonPrebel.Infrastructure.Excel.OpenXmlWorkbookWriter>();

                // §3 y §2.11: el PDF de la fase 3 con su cifrado. PdfSharpCore es la única librería libre
                // que cifra con contraseña (MIT); PDFsharp 6 y iText son AGPL y QuestPDF no cifra.
                services.AddSingleton<IPdfReportBuilder, FonPrebel.Infrastructure.Pdf.PdfReportBuilder>();

                services.AddSingleton<ExecutionViewModel>();
                services.AddSingleton<HistoryViewModel>();
                services.AddSingleton<LogsViewModel>();
                services.AddSingleton<SettingsViewModel>();
                services.AddSingleton<MetricsViewModel>();
                services.AddSingleton<ConnectionsViewModel>();
                services.AddSingleton<LoginViewModel>();

                services.AddSingleton<MainWindowViewModel>();
                services.AddSingleton<MainWindow>();
            })
            .Build();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        await _host.StartAsync();

        Log.Information("Aplicación iniciada — versión {Version}", typeof(App).Assembly.GetName().Version?.ToString() ?? "desconocida");

        // S3: la base se prepara antes de abrir la ventana; si no se pudo, el error se muestra de forma
        // visible y la aplicación se cierra, en vez de quedar abierta sin persistencia.
        DatabaseStartupService database = _host.Services.GetRequiredService<DatabaseStartupService>();
        if (!database.Succeeded)
        {
            ShowDatabaseStartupError(database.Failure);
            Shutdown(1);
            base.OnStartup(e);

            return;
        }

        // S6: se registran las claves del diseño de datos y se siembran sólo los dos valores que el
        // spec confirma. Es idempotente: no duplica ni sobreescribe lo que el analista ya guardó.
        IAppConfigurationStore configurationStore = _host.Services.GetRequiredService<IAppConfigurationStore>();
        ConfigurationWriteResult seeded = await configurationStore.EnsureDefaultsAsync();
        if (!seeded.Succeeded)
        {
            Log.Warning("No se pudieron sembrar los parámetros de configuración: {Outcome}", seeded.Outcome);
        }

        // S18: la configuración se lee y se valida antes de mostrar la ventana, para que el gate de
        // INICIAR arranque con el estado real y no con un supuesto.
        SettingsViewModel settings = _host.Services.GetRequiredService<SettingsViewModel>();
        await settings.LoadAsync();

        MainWindow window = _host.Services.GetRequiredService<MainWindow>();
        window.Show();

        // S160 (spec 0.57, §2.29 regla 3): cada corrida respalda la bitácora del día antes de escribir su primera
        // línea, de modo que la carpeta de respaldos acumula una copia por cada vez que se borra o se ejecuta.
        ExecutionViewModel execution = _host.Services.GetRequiredService<ExecutionViewModel>();
        _runStartLogBackup = new RunStartLogBackup(
            _host.Services.GetRequiredService<ILogBackupService>(),
            execution,
            nameof(ExecutionViewModel.IsRunning),
            () => execution.IsRunning);

        base.OnStartup(e);
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _runStartLogBackup?.Dispose();
        _runStartLogBackup = null;

        Log.Information("Aplicación cerrada");

        await _host.StopAsync(TimeSpan.FromSeconds(5));
        _host.Dispose();

        // Cierra los archivos de bitácora del día en curso antes de salir.
        Log.CloseAndFlush();

        base.OnExit(e);
    }

    /// <summary>
    /// S17: las excepciones no controladas se registran en <c>errores.log</c>; nunca se registran
    /// credenciales ni datos sensibles.
    /// </summary>
    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Error no controlado en la interfaz");
    }

    /// <summary>
    /// S3: el detalle del fallo de la base se muestra en pantalla y queda en <c>errores.log</c>; no se
    /// borra ni se recrea el archivo, y el mensaje no incluye credenciales.
    /// </summary>
    private static void ShowDatabaseStartupError(Exception? failure)
    {
        string detail = failure?.Message ?? "Error desconocido";

        MessageBox.Show(
            "No se pudo preparar la base de datos local.\n\n" +
            $"Detalle: {detail}\n\n" +
            "La base existente no se borró ni se recreó. Revisa el archivo errores.log del día antes de " +
            "volver a abrir la aplicación.",
            "Base de datos no disponible",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}
