using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace FonPrebel.Application.Services;

/// <summary>
/// S168: cierre de las ventanas de Edge huérfanas del perfil propio de la aplicación, antes de abrir Edge
/// (la comprobación, el reingreso y el envío abren Edge por este mismo camino).
/// </summary>
public interface IOutlookProfileWindowCleaner
{
    /// <summary>
    /// Cierra las ventanas de Edge de una corrida anterior que usen el perfil propio: primero cierre suave,
    /// después forzado si no terminó. Nunca toca el Edge personal del analista ni una ruta parecida, y una
    /// falla de la revisión no detiene la apertura (el fallo real, si llega, sale con su motivo).
    /// </summary>
    /// <param name="profileDirectory">Carpeta del perfil propio de la aplicación.</param>
    /// <param name="appHasLiveBrowser">
    /// S172 (spec 0.66): verdadero cuando la propia aplicación tiene su navegador de Outlook vivo (la ventana
    /// del reingreso o la espera del doble factor). Los procesos de esa instancia viva no se pueden
    /// identificar con certeza por fuera de Playwright, así que el limpiador no cierra nada y lo registra.
    /// </param>
    void CloseOrphanWindows(string profileDirectory, bool appHasLiveBrowser = false);
}

/// <summary>Un proceso de Edge visto por el sistema, con su línea de comandos completa.</summary>
/// <param name="Id">Identificador del proceso.</param>
/// <param name="CommandLine">Línea de comandos; nula cuando el sistema no la entregó (nunca se cierra sin ella).</param>
public sealed record OutlookEdgeProcessSnapshot(int Id, string? CommandLine);

/// <summary>
/// S168: fuente de los procesos de Edge que corren en el equipo. La usa el cierre de ventanas huérfanas del
/// perfil propio y la clasificación del motivo cuando Edge no abre. Las pruebas la sustituyen por un doble.
/// </summary>
public interface IOutlookEdgeProcessSource
{
    /// <summary>Procesos de Edge vivos en este instante, con su línea de comandos.</summary>
    IReadOnlyList<OutlookEdgeProcessSnapshot> ListEdgeProcesses();

    /// <summary>
    /// Intenta el cierre normal de la ventana del proceso (como el botón de cerrar) y espera a que termine
    /// dentro del plazo. Verdadero si el proceso ya no está; falso si sigue vivo y hay que forzarlo.
    /// </summary>
    bool TryCloseWindow(int processId, TimeSpan wait);

    /// <summary>Fuerza el cierre del proceso y de todo su árbol; verdadero si terminó.</summary>
    bool TryForceKill(int processId);
}

/// <summary>
/// S168: cierra las ventanas de Edge **huérfanas** del perfil propio de la aplicación antes de abrir Edge.
/// Chromium no admite dos instancias sobre la misma carpeta de perfil: si quedó viva una ventana de una
/// corrida anterior (o de un cierre a la fuerza), el lanzamiento muere al instante y la comprobación responde
/// «no se pudo comprobar la sesión en Edge» en milisegundos. La regla de seguridad es innegociable: sólo se
/// cierra un proceso cuya línea de comandos declara <b>exactamente</b> el perfil de la aplicación (el valor
/// completo de su argumento <c>user-data-dir</c>, nunca un fragmento), así que el Edge personal del analista
/// y toda ruta parecida quedan intocados. Primero cierre suave (como el botón de cerrar) y después, y sólo
/// después, forzado.
/// </summary>
public sealed partial class OutlookProfileWindowCleaner : IOutlookProfileWindowCleaner
{
    /// <summary>Plazo que se espera al cierre suave antes de forzar el proceso.</summary>
    public static readonly TimeSpan GracefulCloseWait = TimeSpan.FromSeconds(5);

    /// <summary>Nombre del proceso del Edge instalado (§2.30 r1).</summary>
    public const string EdgeProcessName = "msedge";

    private readonly IOutlookEdgeProcessSource _source;

    /// <param name="source">Fuente de procesos; por omisión la real del equipo. Las pruebas pasan un doble.</param>
    public OutlookProfileWindowCleaner(IOutlookEdgeProcessSource? source = null) =>
        _source = source ?? new WindowsOutlookEdgeProcessSource();

    /// <inheritdoc />
    public void CloseOrphanWindows(string profileDirectory, bool appHasLiveBrowser = false)
    {
        if (string.IsNullOrWhiteSpace(profileDirectory))
        {
            return;
        }

        // S172: con el navegador propio de la aplicación vivo —la ventana del reingreso o la espera del
        // doble factor—, sus procesos no se pueden distinguir con certeza de los de una corrida anterior
        // (ningún PID del contexto vivo es consultable por fuera de Playwright), así que cerrar aquí podría
        // matar la propia ventana: no se cierra nada y el motivo queda registrado.
        if (appHasLiveBrowser)
        {
            Serilog.Log.Logger.Warning(
                "Sesión de Outlook: la aplicación tiene su navegador de Outlook vivo, así que no se cierra ninguna ventana del perfil propio.");

            return;
        }

        try
        {
            List<OutlookEdgeProcessSnapshot> candidates = _source
                .ListEdgeProcesses()
                .Where(process => OwnsProfile(process.CommandLine, profileDirectory))
                .ToList();

            if (candidates.Count == 0)
            {
                return;
            }

            Serilog.Log.Logger.Warning(
                "Sesión de Outlook: hay {Cantidad} procesos de Edge de una corrida anterior usando el perfil propio de la aplicación; se cierran antes de abrir Edge.",
                candidates.Count);

            List<int> stubborn = [];
            foreach (OutlookEdgeProcessSnapshot candidate in candidates)
            {
                if (!_source.TryCloseWindow(candidate.Id, GracefulCloseWait))
                {
                    stubborn.Add(candidate.Id);
                }
            }

            foreach (int processId in stubborn)
            {
                Serilog.Log.Logger.Warning(
                    "Sesión de Outlook: el proceso {Proceso} del perfil propio no cerró con el cierre normal; se fuerza su cierre.",
                    processId);
                _source.TryForceKill(processId);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // La limpieza es un favor: si no se pudo revisar, la apertura continúa igual y el fallo real,
            // si llega, sale con su motivo en la tarjeta (S168).
            Serilog.Log.Logger.Warning(
                exception,
                "No se pudieron revisar las ventanas de Edge del perfil propio de la aplicación; la apertura continúa igual.");
        }
    }

    /// <summary>
    /// La regla de propiedad del perfil: la línea de comandos debe traer el perfil como el valor completo de
    /// un argumento <c>--user-data-dir</c>, comparado sin mayúsculas y sin barras finales. Un fragmento no
    /// basta: «Outlook Extra», «Outlook2» o una carpeta hermana jamás cuentan, y un proceso sin línea de
    /// comandos nunca es del perfil.
    /// </summary>
    public static bool OwnsProfile(string? commandLine, string profileDirectory)
    {
        if (string.IsNullOrWhiteSpace(commandLine) || string.IsNullOrWhiteSpace(profileDirectory))
        {
            return false;
        }

        string normalizedProfile = NormalizePath(profileDirectory);
        const string Flag = "--user-data-dir=";

        foreach (string argument in SplitArguments(commandLine))
        {
            if (!argument.StartsWith(Flag, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string value = Unquote(argument[Flag.Length..]);

            if (value.Length > 0
                && string.Equals(NormalizePath(value), normalizedProfile, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizePath(string path) =>
        path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static string Unquote(string value) => value.Trim().Trim('"').Trim();

    /// <summary>
    /// Parte la línea de comandos en argumentos respetando las comillas dobles: un dato entre comillas puede
    /// contener espacios (la ruta del perfil) y no se corta. Sin comillas no se puede leer una ruta con
    /// espacios con certeza, así que esos fragmentos nunca se consideran del perfil.
    /// </summary>
    private static IEnumerable<string> SplitArguments(string commandLine)
    {
        StringBuilder current = new();
        bool insideQuotes = false;

        foreach (char character in commandLine)
        {
            switch (character)
            {
                case '"':
                    insideQuotes = !insideQuotes;
                    current.Append(character);

                    break;
                case ' ' or '\t' when !insideQuotes:
                    if (current.Length > 0)
                    {
                        yield return current.ToString();
                        current.Clear();
                    }

                    break;
                default:
                    current.Append(character);

                    break;
            }
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }
}

/// <summary>
/// Fuente real de los procesos de Edge del equipo: los lista con su línea de comandos por WMI (a través de
/// PowerShell) y los cierra con la API de procesos. Sin línea de comandos no se cierra nada, y una falla de
/// la fuente deja la lista vacía: mejor no cerrar que cerrar de más.
/// </summary>
internal sealed class WindowsOutlookEdgeProcessSource : IOutlookEdgeProcessSource
{
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan KillWait = TimeSpan.FromSeconds(3);

    public IReadOnlyList<OutlookEdgeProcessSnapshot> ListEdgeProcesses()
    {
        try
        {
            const string script =
                "Get-CimInstance Win32_Process -Filter \"Name='msedge.exe'\" | " +
                "Select-Object ProcessId,CommandLine | ConvertTo-Json -Compress";

            return ParseProcesses(RunPowerShell(script));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Serilog.Log.Logger.Warning(
                exception,
                "No se pudo listar los procesos de Edge con su línea de comandos; no se cierra ninguna ventana.");

            return [];
        }
    }

    public bool TryCloseWindow(int processId, TimeSpan wait)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);

            if (process.HasExited)
            {
                return true;
            }

            if (process.MainWindowHandle == IntPtr.Zero)
            {
                // Un proceso sin ventana no se puede cerrar con el botón: cuenta como vivo y se fuerza luego.
                return false;
            }

            process.CloseMainWindow();

            return process.WaitForExit((int)wait.TotalMilliseconds) || process.HasExited;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // El proceso ya no existe: para el cierre suave, eso es que terminó.
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }

    public bool TryForceKill(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);

            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            process.WaitForExit((int)KillWait.TotalMilliseconds);

            return process.HasExited;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>Corre el consulta de WMI con un tope de espera y sin ventana; falla en silencio.</summary>
    private static string RunPowerShell(string script)
    {
        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

        using Process powershell = new()
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments =
                    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            },
        };

        powershell.Start();
        Task<string> output = powershell.StandardOutput.ReadToEndAsync();

        if (!powershell.WaitForExit((int)ListTimeout.TotalMilliseconds))
        {
            try
            {
                powershell.Kill(entireProcessTree: true);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // El proceso de consulta se quedó colgado: se sigue sin lista.
            }

            return string.Empty;
        }

        return output.GetAwaiter().GetResult();
    }

    private static IReadOnlyList<OutlookEdgeProcessSnapshot> ParseProcesses(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return [];
        }

        List<OutlookEdgeProcessSnapshot> processes = [];

        using JsonDocument document = JsonDocument.Parse(output);
        JsonElement root = document.RootElement;

        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement element in root.EnumerateArray())
            {
                Add(element, processes);
            }
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            // Con un solo proceso ConvertTo-Json devuelve el objeto sin arreglo.
            Add(root, processes);
        }

        return processes;
    }

    private static void Add(JsonElement element, List<OutlookEdgeProcessSnapshot> processes)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty("ProcessId", out JsonElement id)
            || id.ValueKind != JsonValueKind.Number)
        {
            return;
        }

        string? commandLine = element.TryGetProperty("CommandLine", out JsonElement line)
            && line.ValueKind == JsonValueKind.String
            ? line.GetString()
            : null;

        processes.Add(new OutlookEdgeProcessSnapshot(id.GetInt32(), commandLine));
    }
}
