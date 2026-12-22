using System.Globalization;
using System.IO;
using System.Text;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Tests.Configuration;
using FonPrebel.Tests.Presentation;
using Serilog;

namespace FonPrebel.Tests.Logging;

/// <summary>
/// S160 (spec 0.57, §2.29 regla 3): la bitácora tiene respaldo, igual que el Excel de insumos. Antes de vaciar un
/// log —y al empezar cada corrida— se copia el archivo del día a la carpeta de respaldos del día con la hora en el
/// nombre, y recién después se vacía el actual; el propio log deja constancia de la hora en que se pidió el
/// borrado, escrita antes de copiar para que la copia contenga el rastro. Si la copia falla, el log no se borra y
/// la pantalla lo dice.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class LogBackupTests : IDisposable
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;
    private readonly ILogFileWriter _writer;
    private readonly ILogPathProvider _logPaths;
    private readonly ILogBackupService _backup;

    public LogBackupTests()
    {
        _paths = new AppPaths(_temp.Path);
        FonPrebelLogging.CreateConfiguration(_paths, out ILogFileWriter writer);
        _writer = writer;

        // La prueba no configura carpeta de salida: la bitácora y sus respaldos viven bajo la salida local, que es
        // el mismo punto de rutas que usa la aplicación (LogPathProvider).
        _logPaths = new LogPathProvider(_paths.Root, _paths.SalidaDirectory, () => null);
        _backup = new LogBackupService(_logPaths);
    }

    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// S160: al vaciar un log, la copia queda en la carpeta de respaldos del día con la hora en el nombre y la
    /// constancia de la hora del borrado dentro; el original queda en cero y la constancia se escribió antes de
    /// copiar, no después.
    /// </summary>
    [Fact]
    public async Task S160_clearing_a_log_copies_it_with_the_hour_in_the_name_and_then_empties_it()
    {
        string source = _paths.ExecutionLogPath(Today);
        await File.WriteAllLinesAsync(source, ["línea uno", "línea dos"]);

        SpyBackup spy = new(_backup);
        LogsViewModel viewModel = new(_paths, _writer, new FakeConfirmationDialog { Response = true }, spy);
        await RefreshAsync(viewModel);

        string before = DateTime.Now.ToString("yyyy-MM-dd HH-mm", CultureInfo.InvariantCulture);
        await viewModel.ClearExecutionCommand.ExecuteAsync(null);
        await RefreshAsync(viewModel);
        string after = DateTime.Now.ToString("yyyy-MM-dd HH-mm", CultureInfo.InvariantCulture);

        // El original queda vacío y sin error en pantalla.
        Assert.Empty(await File.ReadAllLinesAsync(source));
        Assert.False(viewModel.HasReadError, viewModel.ReadErrorText);

        // La copia quedó en la carpeta de respaldos del día, con la hora en el nombre.
        string copy = Assert.Single(Directory.GetFiles(_paths.LogsBackupDirectory(Today)));
        string name = Path.GetFileName(copy);

        Assert.Matches(@"^ejecucion \d{4}-\d{2}-\d{2} \d{2}-\d{2}\.log$", name);
        Assert.True(
            name == $"ejecucion {before}.log" || name == $"ejecucion {after}.log",
            $"El nombre del respaldo tiene que llevar la hora del borrado: «{name}».");

        // La copia tiene lo que había y el rastro de a qué hora se pidió el borrado.
        string[] copied = await File.ReadAllLinesAsync(copy);

        Assert.Equal(3, copied.Length);
        Assert.Equal("línea uno", copied[0]);
        Assert.Equal("línea dos", copied[1]);
        Assert.Matches(
            @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} \| INFO \| Bitácora: se pidió vaciar ejecucion\.log a las \d{2}:\d{2}:\d{2}\.$",
            copied[2]);

        // La línea ya estaba en el archivo cuando se copió: la copia no se hizo antes de escribirla.
        Assert.NotNull(spy.SeenBeforeCopy);
        Assert.Contains("se pidió vaciar ejecucion.log", spy.SeenBeforeCopy, StringComparison.Ordinal);
    }

    /// <summary>
    /// S160: en la carpeta del día se acumulan tantas copias como veces se borre; dos borrados del mismo minuto no
    /// se pisan.
    /// </summary>
    [Fact]
    public async Task S160_each_clear_accumulates_another_copy_in_the_days_backup_folder()
    {
        string source = _paths.ExecutionLogPath(Today);
        await File.WriteAllLinesAsync(source, ["primera vuelta"]);

        LogsViewModel viewModel = new(_paths, _writer, new FakeConfirmationDialog { Response = true }, _backup);
        await RefreshAsync(viewModel);

        await viewModel.ClearExecutionCommand.ExecuteAsync(null);
        await RefreshAsync(viewModel);

        await File.WriteAllLinesAsync(source, ["segunda vuelta"]);
        await viewModel.ClearExecutionCommand.ExecuteAsync(null);
        await RefreshAsync(viewModel);

        string folder = _paths.LogsBackupDirectory(Today);
        string[] copies = Directory.GetFiles(folder);

        Assert.Equal(2, copies.Length);
        Assert.Equal(2, copies.Select(Path.GetFileName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains(copies, copy => ReadShared(copy).Contains("primera vuelta", StringComparison.Ordinal));
        Assert.Contains(copies, copy => ReadShared(copy).Contains("segunda vuelta", StringComparison.Ordinal));
        Assert.Empty(await File.ReadAllLinesAsync(source));
    }

    /// <summary>
    /// S160: si la copia falla, la aplicación no borra el log —mejor un aviso que perder la evidencia— y lo dice en
    /// la pantalla.
    /// </summary>
    [Fact]
    public async Task S160_when_the_copy_fails_the_log_is_not_cleared_and_the_screen_says_so()
    {
        string source = _paths.ExecutionLogPath(Today);
        await File.WriteAllLinesAsync(source, ["línea uno", "línea dos", "línea tres"]);

        // Un archivo con el nombre de la carpeta de las copias (S163: «Descartados») impide crearla: la copia no se puede hacer.
        await File.WriteAllTextAsync(Path.Combine(_paths.LogsDirectory, LogPathProvider.BackupFolderName), "bloqueo");

        LogsViewModel viewModel = new(_paths, _writer, new FakeConfirmationDialog { Response = true }, _backup);
        await RefreshAsync(viewModel);

        await viewModel.ClearExecutionCommand.ExecuteAsync(null);
        await RefreshAsync(viewModel);

        string[] remaining = await File.ReadAllLinesAsync(source);

        Assert.Contains("línea uno", remaining, StringComparer.Ordinal);
        Assert.Contains("línea dos", remaining, StringComparer.Ordinal);
        Assert.Contains("línea tres", remaining, StringComparer.Ordinal);

        Assert.True(viewModel.HasReadError);
        Assert.Contains("No se pudo respaldar la bitácora del día", viewModel.ReadErrorText, StringComparison.Ordinal);
        Assert.Contains("No se borró nada", viewModel.ReadErrorText, StringComparison.Ordinal);

        // La bitácora sigue a la vista: la evidencia no se perdió.
        Assert.Equal(remaining.Length, viewModel.ExecutionLineCount);
        Assert.Contains("línea uno", viewModel.ExecutionLogText, StringComparison.Ordinal);
    }

    /// <summary>
    /// S160: al empezar una corrida se copia el log del día al directorio de respaldos, con la hora en el nombre y
    /// con lo que había escrito hasta ese momento.
    /// </summary>
    [Fact]
    public async Task S160_starting_a_run_copies_the_days_log_to_the_backup_folder()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        Log.Information("{Texto}", "bitácora escrita antes de la corrida");

        ILogPathProvider logPaths = new LogPathProvider(fixture.Paths.Root, fixture.Paths.SalidaDirectory, () => null);
        ILogBackupService backup = new LogBackupService(logPaths);

        using RunStartLogBackup watcher = new(
            backup,
            fixture.Execution,
            nameof(ExecutionViewModel.IsRunning),
            () => fixture.Execution.IsRunning);

        await fixture.RunAsync();

        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        string folder = logPaths.BackupDirectory(today);
        string copy = Assert.Single(Directory.GetFiles(folder, "ejecucion *.log"));

        Assert.Matches(@"^ejecucion \d{4}-\d{2}-\d{2} \d{2}-\d{2}( \(\d+\))?\.log$", Path.GetFileName(copy));
        Assert.Contains(
            "bitácora escrita antes de la corrida",
            ReadShared(copy),
            StringComparison.Ordinal);
    }

    private static string ReadShared(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        return reader.ReadToEnd();
    }

    private static async Task RefreshAsync(LogsViewModel viewModel)
    {
        await WaitUntilIdleAsync(viewModel);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        await WaitUntilIdleAsync(viewModel);
    }

    private static async Task WaitUntilIdleAsync(LogsViewModel viewModel)
    {
        for (int attempt = 0; attempt < 500 && viewModel.RefreshCommand.IsRunning; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.False(viewModel.RefreshCommand.IsRunning, "La lectura de las bitácoras no terminó a tiempo.");
    }

    /// <summary>
    /// Dobla el respaldo para mirar el archivo del log en el instante exacto en que se copia: así se comprueba que
    /// la constancia de la hora del borrado ya estaba escrita antes de la copia.
    /// </summary>
    private sealed class SpyBackup : ILogBackupService
    {
        private readonly ILogBackupService _inner;

        public SpyBackup(ILogBackupService inner) => _inner = inner;

        /// <summary>Contenido del archivo original cuando se pidió la copia; nulo si no se pidió.</summary>
        public string? SeenBeforeCopy { get; private set; }

        public LogBackupResult? Backup(string sourcePath, DateOnly day, DateTime requestedAtLocal)
        {
            SeenBeforeCopy = File.Exists(sourcePath) ? ReadShared(sourcePath) : null;

            return _inner.Backup(sourcePath, day, requestedAtLocal);
        }

        public IReadOnlyList<LogBackupResult> BackupDay(DateOnly day, DateTime requestedAtLocal) =>
            _inner.BackupDay(day, requestedAtLocal);
    }
}
