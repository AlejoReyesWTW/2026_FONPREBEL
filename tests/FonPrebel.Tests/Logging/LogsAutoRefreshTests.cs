using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Presentation;
using Serilog;
using Serilog.Core;
using Xunit;

namespace FonPrebel.Tests.Logging;

/// <summary>
/// S142: la pantalla de Logs se refresca sola, como el Historial. Al entrar a la sección lee el disco en el acto
/// —así lo escrito desde la última visita ya está a la vista— y mientras está visible vuelve a leer cada dos
/// segundos; al salir se detiene. El botón «Actualizar» sigue existiendo y el «Borrar» sigue recargando la vista.
/// </summary>
/// <remarks>
/// Todo se afirma sobre los archivos reales de un directorio temporal, escritos con la bitácora de la aplicación
/// y leídos con el mismo lector de la pantalla. El ciclo escribir→borrar→escribir se lee siempre compartido
/// (<c>FileShare.ReadWrite | FileShare.Delete</c>), como lo hace <see cref="LogFileReader"/>: el sink tiene el
/// archivo abierto para escribir.
/// </remarks>
[Collection(LogCollection.Name)]
public sealed class LogsAutoRefreshTests : IDisposable
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;
    private readonly ILogFileWriter _writer;
    private readonly Logger _logger;

    public LogsAutoRefreshTests()
    {
        _paths = new AppPaths(_temp.Path);
        _logger = FonPrebelLogging.CreateConfiguration(_paths, out ILogFileWriter writer).CreateLogger();
        _writer = writer;
    }

    public void Dispose()
    {
        _logger.Dispose();
        _temp.Dispose();
    }

    /// <summary>
    /// Al activar la sección —lo que la vista hace en <c>Loaded</c>— el panel lee el disco en el acto: lo que la
    /// aplicación escribió mientras el analista estaba en otra sección aparece en los tres paneles al entrar.
    /// </summary>
    [Fact]
    public async Task Activate_refreshes_the_panel_with_what_is_on_disk()
    {
        LogsViewModel viewModel = new(_paths, _writer);
        viewModel.RefreshInterval = TimeSpan.FromHours(1);
        await WaitUntilIdleAsync(viewModel);
        Assert.Equal(0, viewModel.ExecutionLineCount);

        _logger.Information("{Texto}", "ejecución escrita mientras miraba otra sección");
        _logger.Error("{Texto}", "error escrito mientras miraba otra sección");
        InconsistencyLog.Write(_logger, "incongruencia escrita mientras miraba otra sección");

        viewModel.Activate();

        await WaitUntilAsync(() => viewModel.ExecutionLineCount == 3, 4000);

        Assert.Equal(1, viewModel.ErrorLineCount);
        Assert.Equal(1, viewModel.InconsistencyLineCount);
        Assert.Contains(
            "ejecución escrita mientras miraba otra sección",
            viewModel.ExecutionLogText,
            StringComparison.Ordinal);
        Assert.Contains(
            "error escrito mientras miraba otra sección",
            viewModel.ErrorLogText,
            StringComparison.Ordinal);
        Assert.Contains(
            "incongruencia escrita mientras miraba otra sección",
            viewModel.InconsistencyLogText,
            StringComparison.Ordinal);

        viewModel.Deactivate();
    }

    /// <summary>
    /// Mientras la sección está visible, el panel se rellena solo: la línea que la aplicación escribe después
    /// aparece sin pulsar «Actualizar» y sin encender el indicador de carga de la pantalla.
    /// </summary>
    [Fact]
    public async Task While_active_the_panel_refreshes_itself_without_pressing_update()
    {
        LogsViewModel viewModel = new(_paths, _writer);
        viewModel.RefreshInterval = TimeSpan.FromMilliseconds(40);
        await WaitUntilIdleAsync(viewModel);
        viewModel.Activate();
        await WaitUntilIdleAsync(viewModel);
        Assert.Equal(0, viewModel.ExecutionLineCount);

        bool busy = false;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(LogsViewModel.IsBusy) && viewModel.IsBusy)
            {
                busy = true;
            }
        };

        _logger.Information("{Texto}", "ejecución que llega con la pantalla abierta");

        await WaitUntilAsync(() => viewModel.ExecutionLineCount == 1, 4000);

        Assert.Contains(
            "ejecución que llega con la pantalla abierta",
            viewModel.ExecutionLogText,
            StringComparison.Ordinal);
        Assert.False(busy, "El refresco automático no debe encender el indicador de carga de la pantalla.");

        viewModel.Deactivate();
    }

    /// <summary>
    /// Al salir de la sección (<c>Unloaded</c>) el refresco automático se detiene: lo que se escribe después queda
    /// en el archivo, pero el panel ya no se mueve solo.
    /// </summary>
    [Fact]
    public async Task Deactivate_stops_the_automatic_refresh()
    {
        LogsViewModel viewModel = new(_paths, _writer);
        viewModel.RefreshInterval = TimeSpan.FromMilliseconds(40);
        await WaitUntilIdleAsync(viewModel);
        viewModel.Activate();
        await WaitUntilIdleAsync(viewModel);

        viewModel.Deactivate();

        _logger.Information("{Texto}", "ejecución que no debe aparecer sola");
        await Task.Delay(300);

        Assert.Equal(0, viewModel.ExecutionLineCount);
        Assert.Single(LogFileReader.ReadLastLines(_paths.ExecutionLogPath(Today), 10));
    }

    /// <summary>
    /// El ciclo del analista: «Borrar» recarga la pantalla (queda en cero) y la línea que la aplicación escribe
    /// después se ve sola, sin reiniciar y sin pulsar «Actualizar», con el archivo limpio: sin bytes nulos, sin
    /// hueco al principio y sin rastro de lo borrado.
    /// </summary>
    [Fact]
    public async Task Clearing_a_log_reloads_the_panel_and_the_next_line_shows_up_without_restarting()
    {
        _logger.Information("{Texto}", "ejecución de antes de borrar");

        LogsViewModel viewModel = new(_paths, _writer);
        viewModel.RefreshInterval = TimeSpan.FromMilliseconds(40);
        await WaitUntilIdleAsync(viewModel);
        Assert.Equal(1, viewModel.ExecutionLineCount);

        viewModel.Activate();
        await WaitUntilIdleAsync(viewModel);

        await viewModel.ClearExecutionCommand.ExecuteAsync(null);
        await WaitUntilIdleAsync(viewModel);

        Assert.Equal(0, viewModel.ExecutionLineCount);
        Assert.Equal(0, new FileInfo(_paths.ExecutionLogPath(Today)).Length);

        _logger.Information("{Texto}", "ejecución escrita después de borrar");

        await WaitUntilAsync(() => viewModel.ExecutionLineCount == 1, 4000);

        Assert.Contains("ejecución escrita después de borrar", viewModel.ExecutionLogText, StringComparison.Ordinal);
        Assert.DoesNotContain("ejecución de antes de borrar", viewModel.ExecutionLogText, StringComparison.Ordinal);

        byte[] bytes = ReadSharedBytes(_paths.ExecutionLogPath(Today));
        string text = Encoding.UTF8.GetString(bytes);

        Assert.DoesNotContain((byte)0, bytes);
        Assert.True(
            Regex.IsMatch(text, @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} \| ", RegexOptions.CultureInvariant),
            $"El archivo no empieza con una línea de bitácora: «{text}»");
        Assert.Single(LogFileReader.ReadLastLines(_paths.ExecutionLogPath(Today), 10));

        viewModel.Deactivate();
    }

    /// <summary>
    /// La vista avisa al ViewModel cuándo está visible: en <c>Loaded</c> llama a <c>Activate</c> —lectura
    /// inmediata y refresco automático— y en <c>Unloaded</c> a <c>Deactivate</c>, que lo detiene.
    /// </summary>
    [Fact]
    public async Task LogsView_activates_on_Loaded_and_deactivates_on_Unloaded()
    {
        LogsViewModel viewModel = new(_paths, _writer);
        viewModel.RefreshInterval = TimeSpan.FromMilliseconds(40);
        await WaitUntilIdleAsync(viewModel);
        Assert.Equal(0, viewModel.ExecutionLineCount);

        StaTest.Run(() =>
        {
            LogsView view = new() { DataContext = viewModel };

            view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));

            _logger.Information("{Texto}", "ejecución escrita con la vista cargada");
            WaitUntil(() => viewModel.ExecutionLineCount == 1, 4000);
            Assert.Contains(
                "ejecución escrita con la vista cargada",
                viewModel.ExecutionLogText,
                StringComparison.Ordinal);

            view.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));

            _logger.Information("{Texto}", "ejecución escrita con la vista descargada");
            Thread.Sleep(300);
            Assert.Equal(1, viewModel.ExecutionLineCount);
        });
    }

    /// <summary>
    /// S149 (T96): un tick que ya entró en su lectura en segundo plano cuando la sección se cierra no toca el
    /// panel. La vuelta se retiene dentro de la lectura —el punto exacto donde la suite completa disparaba la
    /// carrera entre el temporizador y <c>Unloaded</c>—, se cierra la sección, se escribe una línea y recién
    /// entonces la vuelta sigue leyendo: el panel tiene que quedar como estaba, sin la línea nueva.
    /// </summary>
    [Fact]
    public async Task A_tick_that_is_already_reading_when_the_section_closes_does_not_refresh_the_panel()
    {
        LogsViewModel viewModel = new(_paths, _writer);
        viewModel.RefreshInterval = TimeSpan.FromMilliseconds(40);
        await WaitUntilIdleAsync(viewModel);
        Assert.Equal(0, viewModel.ExecutionLineCount);

        using ManualResetEventSlim readEntered = new(false);
        using ManualResetEventSlim releaseRead = new(false);
        viewModel.AutomaticReadEntered = () =>
        {
            readEntered.Set();
            releaseRead.Wait(TimeSpan.FromSeconds(10));
        };

        viewModel.Activate();
        await WaitUntilIdleAsync(viewModel);

        Assert.True(readEntered.Wait(TimeSpan.FromSeconds(4)), "El tick automático no entró a leer a tiempo.");

        viewModel.Deactivate();
        _logger.Information("{Texto}", "ejecución escrita con la sección ya cerrada");
        releaseRead.Set();

        await WaitUntilAsync(() => !viewModel.IsAutomaticRefreshPending, 4000);

        Assert.Equal(0, viewModel.ExecutionLineCount);
        Assert.DoesNotContain(
            "ejecución escrita con la sección ya cerrada",
            viewModel.ExecutionLogText,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Un tick automático sin novedades no relee los archivos: si el tamaño y la fecha de los tres no cambiaron,
    /// el panel no vuelve a abrirlos. Cuando uno cambia, la lectura sí se hace.
    /// </summary>
    [Fact]
    public async Task An_automatic_tick_without_changes_does_not_read_the_files_again()
    {
        LogsViewModel viewModel = new(_paths, _writer);
        viewModel.RefreshInterval = TimeSpan.FromMilliseconds(40);
        await WaitUntilIdleAsync(viewModel);
        viewModel.Activate();
        await WaitUntilIdleAsync(viewModel);

        int readsAfterActivate = viewModel.FileReads;

        Assert.True(readsAfterActivate >= 1, "La activación tiene que leer el disco al menos una vez.");

        await Task.Delay(250);

        Assert.Equal(readsAfterActivate, viewModel.FileReads);

        _logger.Information("{Texto}", "ejecución que cambia los archivos");

        await WaitUntilAsync(() => viewModel.ExecutionLineCount == 1, 4000);

        Assert.True(
            viewModel.FileReads > readsAfterActivate,
            "Un archivo que cambió tiene que volver a leerse en el siguiente tick.");

        viewModel.Deactivate();
    }

    /// <summary>
    /// Lee el archivo como lo lee la pantalla: compartido para lectura, escritura y borrado. Abrirlo con el
    /// <c>FileShare.Read</c> de omisión no sirve mientras la aplicación lo tiene abierto para escribir.
    /// </summary>
    private static byte[] ReadSharedBytes(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using MemoryStream copy = new();

        stream.CopyTo(copy);

        return copy.ToArray();
    }

    private static async Task WaitUntilIdleAsync(LogsViewModel viewModel)
    {
        for (int attempt = 0; attempt < 500 && viewModel.RefreshCommand.IsRunning; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.False(viewModel.RefreshCommand.IsRunning, "La lectura de las bitácoras no terminó a tiempo.");
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMilliseconds)
    {
        for (int elapsed = 0; elapsed < timeoutMilliseconds; elapsed += 20)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.True(condition(), $"La condición no se cumplió dentro de {timeoutMilliseconds} ms.");
    }

    private static void WaitUntil(Func<bool> condition, int timeoutMilliseconds)
    {
        for (int elapsed = 0; elapsed < timeoutMilliseconds; elapsed += 20)
        {
            if (condition())
            {
                return;
            }

            Thread.Sleep(20);
        }

        Assert.True(condition(), $"La condición no se cumplió dentro de {timeoutMilliseconds} ms.");
    }
}
