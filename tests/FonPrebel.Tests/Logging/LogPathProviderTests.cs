using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Tests.Presentation;
using Xunit;

namespace FonPrebel.Tests.Logging;

/// <summary>
/// S159 (spec 0.57, reglas 4 y 7): el proveedor es el punto único de las rutas de la bitácora: la raíz es la
/// subcarpeta <c>Logs</c> de la carpeta de salida configurada —la raíz de las salidas, al lado de los PDFs, los
/// respaldos y los descartados—, o la salida local si no hay carpeta configurada; sigue un cambio hecho en
/// Configuración y nunca tumba la aplicación cuando la configuración no se puede leer.
/// </summary>
public sealed class LogPathProviderTests : IDisposable
{
    private static readonly DateOnly Day = new(2026, 12, 22);

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private string DataRoot => Path.Combine(_temp.Path, "local");

    private string LocalOutput => Path.Combine(DataRoot, "Salida");

    private string Configured => Path.Combine(_temp.Path, "Pruebas");

    [Fact]
    public void The_provider_takes_the_logs_folder_from_the_configured_output_root()
    {
        FakeRunConfigurationStore store = new() { [AppConfigurationKeys.OutputFolder] = Configured };

        LogPathProvider provider = new(DataRoot, LocalOutput, store);

        Assert.Equal(Path.Combine(Configured, "Logs"), provider.LogsDirectory);
        Assert.Equal(Path.Combine(Configured, "Logs", "2026", "DICIEMBRE", "22"), provider.DayDirectory(Day));
        Assert.Equal(
            Path.Combine(Configured, "Logs", "2026", "DICIEMBRE", "22", "ejecucion.log"),
            provider.DayFile(Day, "ejecucion.log"));
        Assert.Equal(
            Path.Combine(Configured, "Logs", "Descartados", "2026", "DICIEMBRE", "22"),
            provider.BackupDirectory(Day));

        // Los días ya escritos se siguen buscando en la raíz antigua de los datos locales (regla 5).
        Assert.Equal(Path.Combine(DataRoot, "Logs", "2026-12-22"), provider.LegacyDayDirectory(Day));
    }

    /// <summary>
    /// S163 (spec 0.59, regla 4): con la raíz bien puesta —la carpeta que contiene los PDFs y no los PDFs mismos—
    /// la bitácora queda en la subcarpeta <c>Logs</c> de la raíz, al lado de <c>PDFs</c>, y nunca dentro de la
    /// carpeta de los PDFs.
    /// </summary>
    [Fact]
    public void The_logs_live_next_to_the_pdfs_folder_and_never_inside_it()
    {
        Directory.CreateDirectory(Path.Combine(Configured, "PDFs"));

        FakeRunConfigurationStore store = new() { [AppConfigurationKeys.OutputFolder] = Configured };

        LogPathProvider provider = new(DataRoot, LocalOutput, store);

        Assert.Equal(Path.Combine(Configured, "Logs"), provider.LogsDirectory);
        Assert.Equal(Path.Combine(Configured, "Logs", "2026", "DICIEMBRE", "22"), provider.DayDirectory(Day));
        Assert.DoesNotContain("PDFs", provider.DayDirectory(Day), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Without_a_configured_output_folder_the_provider_uses_the_local_output()
    {
        FakeRunConfigurationStore store = new();

        LogPathProvider provider = new(DataRoot, LocalOutput, store);

        Assert.Equal(Path.Combine(LocalOutput, "Logs"), provider.LogsDirectory);
        Assert.Equal(Path.Combine(LocalOutput, "Logs", "2026", "DICIEMBRE", "22"), provider.DayDirectory(Day));
        Assert.Equal(
            Path.Combine(LocalOutput, "Logs", "Descartados", "2026", "DICIEMBRE", "22"),
            provider.BackupDirectory(Day));
    }

    [Fact]
    public void The_provider_follows_a_change_of_the_configured_folder_after_its_refresh_interval()
    {
        FakeRunConfigurationStore store = new() { [AppConfigurationKeys.OutputFolder] = Configured };
        LogPathProvider provider = new(DataRoot, LocalOutput, store, TimeSpan.Zero);

        Assert.Equal(Path.Combine(Configured, "Logs"), provider.LogsDirectory);

        string otherRoot = Path.Combine(_temp.Path, "OtraCarpeta");
        store[AppConfigurationKeys.OutputFolder] = otherRoot;

        Assert.Equal(Path.Combine(otherRoot, "Logs"), provider.LogsDirectory);
    }

    [Fact]
    public void A_configuration_that_cannot_be_read_keeps_the_last_known_folder_and_never_throws()
    {
        FakeRunConfigurationStore store = new() { [AppConfigurationKeys.OutputFolder] = Configured };
        LogPathProvider provider = new(DataRoot, LocalOutput, store, TimeSpan.Zero);

        Assert.Equal(Path.Combine(Configured, "Logs"), provider.LogsDirectory);

        LogPathProvider failing = new(DataRoot, LocalOutput, new FailingConfigurationStore(), TimeSpan.Zero);

        Assert.Equal(Path.Combine(LocalOutput, "Logs"), failing.LogsDirectory);

        LogPathProvider throwing = new(DataRoot, LocalOutput, new ThrowingConfigurationStore(), TimeSpan.Zero);

        Assert.Equal(Path.Combine(LocalOutput, "Logs"), throwing.LogsDirectory);
    }

    /// <summary>Almacén que responde «no disponible», como cuando la base todavía no está migrada.</summary>
    private sealed class FailingConfigurationStore : IAppConfigurationStore
    {
        public Task<ConfigurationReadResult<string>> ReadTextAsync(
            string key,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ConfigurationReadResult<string>.Failed(ConfigurationStoreOutcome.StorageUnavailable));

        public Task<ConfigurationIntResult> ReadIntAsync(
            string key,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ConfigurationIntResult.Failed(ConfigurationStoreOutcome.StorageUnavailable));

        public Task<ConfigurationBoolResult> ReadBoolAsync(
            string key,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ConfigurationBoolResult.Failed(ConfigurationStoreOutcome.StorageUnavailable));

        public Task<ConfigurationDurationResult> ReadDurationAsync(
            string key,
            ConfigurationTimeUnit unit,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ConfigurationDurationResult.Failed(ConfigurationStoreOutcome.StorageUnavailable));

        public Task<ConfigurationWriteResult> WriteTextAsync(
            string key,
            string? value,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.StorageUnavailable));

        public Task<ConfigurationWriteResult> WriteIntAsync(
            string key,
            int? value,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.StorageUnavailable));

        public Task<ConfigurationWriteResult> WriteBoolAsync(
            string key,
            bool? value,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.StorageUnavailable));

        public Task<ConfigurationWriteResult> WriteDurationAsync(
            string key,
            TimeSpan? value,
            ConfigurationTimeUnit unit,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.StorageUnavailable));

        public Task<ConfigurationWriteResult> EnsureDefaultsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.StorageUnavailable));
    }

    /// <summary>Almacén que revienta al leer: la bitácora no puede caerse por eso.</summary>
    private sealed class ThrowingConfigurationStore : IAppConfigurationStore
    {
        public Task<ConfigurationReadResult<string>> ReadTextAsync(
            string key,
            CancellationToken cancellationToken = default) =>
            throw new IOException("la base no está disponible");

        public Task<ConfigurationIntResult> ReadIntAsync(
            string key,
            CancellationToken cancellationToken = default) =>
            throw new IOException("la base no está disponible");

        public Task<ConfigurationBoolResult> ReadBoolAsync(
            string key,
            CancellationToken cancellationToken = default) =>
            throw new IOException("la base no está disponible");

        public Task<ConfigurationDurationResult> ReadDurationAsync(
            string key,
            ConfigurationTimeUnit unit,
            CancellationToken cancellationToken = default) =>
            throw new IOException("la base no está disponible");

        public Task<ConfigurationWriteResult> WriteTextAsync(
            string key,
            string? value,
            CancellationToken cancellationToken = default) =>
            throw new IOException("la base no está disponible");

        public Task<ConfigurationWriteResult> WriteIntAsync(
            string key,
            int? value,
            CancellationToken cancellationToken = default) =>
            throw new IOException("la base no está disponible");

        public Task<ConfigurationWriteResult> WriteBoolAsync(
            string key,
            bool? value,
            CancellationToken cancellationToken = default) =>
            throw new IOException("la base no está disponible");

        public Task<ConfigurationWriteResult> WriteDurationAsync(
            string key,
            TimeSpan? value,
            ConfigurationTimeUnit unit,
            CancellationToken cancellationToken = default) =>
            throw new IOException("la base no está disponible");

        public Task<ConfigurationWriteResult> EnsureDefaultsAsync(CancellationToken cancellationToken = default) =>
            throw new IOException("la base no está disponible");
    }
}
