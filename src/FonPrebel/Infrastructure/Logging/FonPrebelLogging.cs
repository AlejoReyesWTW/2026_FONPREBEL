using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.FileStorage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace FonPrebel.Infrastructure.Logging;

/// <summary>
/// Composición única de las bitácoras (S17 y S57): todo va a <c>ejecucion.log</c>, sólo los errores y los
/// fatales van a <c>errores.log</c> y sólo las incongruencias de datos van a <c>inconsistencias.log</c>, las tres
/// por día en la carpeta del día <c>Logs\AAAA\MES EN LETRAS\DÍA\</c> (S159, spec 0.57, regla 1), la misma
/// estructura de carpetas del resto de las salidas pero sin la carpeta del lote. Los días anteriores se escribieron
/// en <c>Logs\AAAA-MM-DD\</c> y con los nombres <c>execution.log</c> y <c>errores.log</c>: se conservan así
/// (§2.29, spec 0.30, regla 1) y se pueden seguir vaciando desde su panel.
/// </summary>
/// <remarks>
/// Nunca se registran contraseñas, credenciales ni datos sensibles (S7, S17): la bitácora recibe
/// mensajes y las cuatro propiedades de contexto, no objetos de configuración ni secretos.
/// <para>
/// Sólo se escribe lo que el analista o el soporte pueden leer y usar: el mínimo global es
/// <see cref="LogEventLevel.Information"/> y las librerías externas se limitan a advertencias.
/// Sin ese recorte, EF Core volcaba en inglés cada comando SQL y cada apertura de conexión, y la
/// bitácora del día llegaba a decenas de miles de líneas que tapaban los mensajes propios.
/// </para>
/// </remarks>
public static class FonPrebelLogging
{
    /// <summary>Configuración de Serilog con los tres destinos de archivo.</summary>
    public static LoggerConfiguration CreateConfiguration(AppPaths paths)
    {
        return CreateConfiguration(paths, out _);
    }

    /// <summary>
    /// Configuración de Serilog con los tres destinos de archivo y el escritor que los vacía (§2.29, spec 0.29,
    /// regla 5): la pantalla Logs borra a través del mismo destino que tiene el archivo abierto.
    /// </summary>
    public static LoggerConfiguration CreateConfiguration(AppPaths paths, out ILogFileWriter writer)
    {
        ArgumentNullException.ThrowIfNull(paths);

        FonPrebelLogLineFormatter formatter = new();

        // Se escribe siempre en la carpeta nueva del día; el vaciado vacía el archivo que la pantalla muestra para
        // ese día —que en un día anterior puede estar en la carpeta antigua, o con el nombre anterior—, así los dos
        // apuntan siempre al mismo archivo (S159, spec 0.57, regla 3).
        DailyFileSink execution = new(
            paths.ExecutionLogPath,
            formatter,
            day => LogFileCatalog.Execution(paths, day).Path);

        DailyFileSink errors = new(
            paths.ErrorLogPath,
            formatter,
            day => LogFileCatalog.Errors(paths, day).Path);

        DailyFileSink inconsistencies = new(
            paths.InconsistencyLogPath,
            formatter,
            day => LogFileCatalog.Inconsistencies(paths, day).Path);

        writer = new LogFileWriter(new Dictionary<string, DailyFileSink>(StringComparer.OrdinalIgnoreCase)
        {
            [AppPaths.ExecutionLogFileName] = execution,
            [AppPaths.ErrorLogFileName] = errors,
            [AppPaths.InconsistencyLogFileName] = inconsistencies,

            // §2.29 (spec 0.30, regla 1): los días anteriores conservan su nombre, así que el botón Borrar de un
            // día anterior tiene que poder vaciar ese archivo. Estos dos destinos no reciben líneas —la aplicación
            // sólo escribe los nombres vigentes—; existen para que el vaciado pase por el mismo camino.
            [AppPaths.LegacyExecutionLogFileName] = new DailyFileSink(paths.LegacyExecutionLogPath, formatter),
            [AppPaths.LegacyErrorLogFileName] = new DailyFileSink(paths.LegacyErrorLogPath, formatter),
        });

        // S57: la bitácora de incongruencias se arma con su propio destino diario y una marca en el evento, así
        // que en ella sólo entra una incongruencia y nunca el resto del recorrido. La misma línea ya está en
        // ejecucion.log como aviso, en el orden de la corrida.
        FilteredLogEventSink inconsistencias = new(inconsistencies, InconsistencyLog.IsInconsistency);

        return new LoggerConfiguration()
            .MinimumLevel.Information()
            // Ruido de infraestructura en inglés: EF Core (SQL, conexiones, comandos) y el host.
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            // S17: una advertencia de EF Core en inglés («compiling a query which loads related
            // collection») no le sirve a nadie y tapa los mensajes propios en ejecucion.log.
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Error)
            .Enrich.FromLogContext()
            .WriteTo.Sink(execution)
            .WriteTo.Sink(errors, restrictedToMinimumLevel: LogEventLevel.Error)
            .WriteTo.Sink(inconsistencias, restrictedToMinimumLevel: LogEventLevel.Warning);
    }

    /// <summary>
    /// Registra las bitácoras en el contenedor del host y deja el logger global listo para los
    /// mensajes de arranque y de cierre.
    /// </summary>
    public static IServiceCollection AddFonPrebelLogging(this IServiceCollection services, AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(paths);

        Logger logger = CreateConfiguration(paths, out ILogFileWriter writer).CreateLogger();

        Log.Logger = logger;

        services.AddSingleton(paths);
        services.AddSingleton(writer);
        services.AddLogging(builder => builder.AddSerilog(logger, dispose: false));

        // S159 (spec 0.57): la raíz de la bitácora es la subcarpeta «Logs» de la carpeta de salida configurada, y esa
        // carpeta vive en la base. El proveedor la lee del almacén de configuración —y la relee cada tanto, para
        // seguir un cambio hecho en Configuración— y deja conectado el punto único de las rutas de la bitácora.
        services.AddSingleton<ILogPathProvider>(provider =>
        {
            LogPathProvider logPaths = new(
                paths.Root,
                paths.SalidaDirectory,
                provider.GetRequiredService<IAppConfigurationStore>());

            paths.OutputFolderSource = logPaths.ConfiguredOutputFolder;

            return logPaths;
        });

        // Se resuelve al empezar el host para que la carpeta configurada esté conectada antes de la primera línea
        // del día: así esa línea ya cae en el «Logs» que corresponde y no en la salida local.
        services.AddSingleton<IHostedService>(provider =>
            new LogPathWarmup(provider.GetRequiredService<ILogPathProvider>()));

        return services;
    }

    /// <summary>
    /// S159: enciende el resolvedor de rutas de la bitácora al arrancar el host, de modo que la carpeta de salida
    /// configurada quede conectada antes de la primera línea que se escribe.
    /// </summary>
    private sealed class LogPathWarmup : IHostedService
    {
        private readonly ILogPathProvider _paths;

        public LogPathWarmup(ILogPathProvider paths)
        {
            _paths = paths;
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            _ = _paths.LogsDirectory;

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
