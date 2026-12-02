using System.IO;
using FonPrebel.Infrastructure.FileStorage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace FonPrebel.Infrastructure.Logging;

/// <summary>
/// Composición única de las bitácoras (S17 y S57): todo va a <c>execution.log</c>, sólo los errores y los
/// fatales van a <c>errors.log</c> y sólo las incongruencias de datos van a <c>inconsistencias.log</c>, las tres
/// por día en <c>Logs\YYYY-MM-DD\</c>.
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

        DailyFileSink execution = new(paths.ExecutionLogPath, formatter);
        DailyFileSink errors = new(paths.ErrorLogPath, formatter);
        DailyFileSink inconsistencies = new(paths.InconsistencyLogPath, formatter);

        writer = new LogFileWriter(new Dictionary<string, DailyFileSink>(StringComparer.OrdinalIgnoreCase)
        {
            [AppPaths.ExecutionLogFileName] = execution,
            [AppPaths.ErrorLogFileName] = errors,
            [AppPaths.InconsistencyLogFileName] = inconsistencies,
        });

        // S57: la bitácora de incongruencias se arma con su propio destino diario y una marca en el evento, así
        // que en ella sólo entra una incongruencia y nunca el resto del recorrido. La misma línea ya está en
        // execution.log como aviso, en el orden de la corrida.
        FilteredLogEventSink inconsistencias = new(inconsistencies, InconsistencyLog.IsInconsistency);

        return new LoggerConfiguration()
            .MinimumLevel.Information()
            // Ruido de infraestructura en inglés: EF Core (SQL, conexiones, comandos) y el host.
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            // S17: una advertencia de EF Core en inglés («compiling a query which loads related
            // collection») no le sirve a nadie y tapa los mensajes propios en execution.log.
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

        return services;
    }
}
