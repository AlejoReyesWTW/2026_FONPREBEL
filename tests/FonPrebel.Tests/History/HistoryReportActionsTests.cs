using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.History;
using static FonPrebel.Tests.History.HistoryTestData;

namespace FonPrebel.Tests.History;

/// <summary>
/// S121 (T69): la fila del Historial ofrece el botón de Excel con el texto emergente «Descargar reporte del
/// lote &lt;código&gt;». Al pulsarlo se genera el informe de la fase 5 en la carpeta del lote y se abre esa
/// carpeta; si el informe ya está escrito no se vuelve a escribir.
/// </summary>
public sealed class HistoryReportActionsTests
{
    private const string BatchCode = "FP-2026-11-003";
    private const string OutputFolder = @"C:\Salida";

    /// <summary>
    /// Fecha de creación del lote en la base: con ella —y no con el mes del período— se resuelve su carpeta (S143).
    /// Va en hora local para que la prueba no dependa de la zona horaria del equipo.
    /// </summary>
    private static readonly DateTime CreatedAt = new(2026, 11, 22, 9, 30, 0, DateTimeKind.Local);

    [Fact]
    public async Task Each_row_exposes_the_excel_action_with_the_tooltip_of_its_batch()
    {
        StubHistoryQuery query = new(() => [Entry(7, BatchCode)]);
        StubNotificationReportService report = new();
        RecordingFolderOpener opener = new();
        RecordingConfirmationDialog confirmation = new();

        using HistoryViewModel viewModel = CreateViewModel(query, report, opener, confirmation);
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Assert.Equal("Descargar reporte del lote FP-2026-11-003", row.ReportToolTip);
        Assert.NotNull(row.DownloadReportCommand);
    }

    [Fact]
    public async Task Downloading_a_report_generates_it_and_asks_to_open_the_folder_of_the_batch()
    {
        StubHistoryQuery query = new(() =>
        [
            Entry(7, BatchCode, periodYear: 2026, periodMonth: 11),
        ]);
        StubNotificationReportService report = new();
        RecordingFolderOpener opener = new();
        RecordingConfirmationDialog confirmation = new();
        StubConfigurationStore configuration = ConfiguredOutputFolder();
        StubRecipientList recipients = new();

        using HistoryViewModel viewModel = CreateViewModel(
            query,
            report,
            opener,
            confirmation,
            configuration,
            recipients);

        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        await row.DownloadReportCommand!.ExecuteAsync(null);

        NotificationReportRequest request = Assert.Single(report.Requests);

        Assert.Equal(BatchCode, request.BatchCode);
        Assert.Equal(2026, request.PeriodYear);
        Assert.Equal(11, request.PeriodMonth);
        Assert.Equal(CreatedAt, request.BatchCreatedAtUtc);
        Assert.Equal(OutputFolder, request.OutputFolder);
        Assert.Single(request.Recipients);
        Assert.Equal(new[] { 7 }, recipients.Batches);

        Assert.Equal(ExpectedBatchFolder(), Assert.Single(opener.Opened));
        Assert.Empty(confirmation.Acknowledged);
    }

    [Fact]
    public async Task An_existing_report_is_not_generated_again_and_only_its_folder_is_opened()
    {
        StubHistoryQuery query = new(() => [Entry(7, BatchCode)]);
        StubNotificationReportService report = new()
        {
            ExistingPath = Path.Combine(
                ExpectedBatchFolder(),
                "Informe de notificaciones FP-2026-11-003.xlsx"),
        };
        RecordingFolderOpener opener = new();
        RecordingConfirmationDialog confirmation = new();
        StubRecipientList recipients = new();

        using HistoryViewModel viewModel = CreateViewModel(
            query,
            report,
            opener,
            confirmation,
            ConfiguredOutputFolder(),
            recipients);

        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        await row.DownloadReportCommand!.ExecuteAsync(null);

        Assert.Empty(report.Requests);
        Assert.Empty(recipients.Batches);
        Assert.Equal(ExpectedBatchFolder(), Assert.Single(opener.Opened));
        Assert.Empty(confirmation.Acknowledged);
    }

    [Fact]
    public async Task Without_the_output_folder_the_report_is_not_generated_and_the_analyst_is_told()
    {
        StubHistoryQuery query = new(() => [Entry(7, BatchCode)]);
        StubNotificationReportService report = new();
        RecordingFolderOpener opener = new();
        RecordingConfirmationDialog confirmation = new();

        using HistoryViewModel viewModel = CreateViewModel(query, report, opener, confirmation);
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        await row.DownloadReportCommand!.ExecuteAsync(null);

        Assert.Empty(report.Requests);
        Assert.Empty(opener.Opened);

        (string title, string message) = Assert.Single(confirmation.Acknowledged);

        Assert.Contains("carpeta de salida", message, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(title));
    }

    [Fact]
    public async Task A_folder_that_cannot_be_opened_is_reported_without_breaking_the_row()
    {
        StubHistoryQuery query = new(() => [Entry(7, BatchCode)]);
        StubNotificationReportService report = new()
        {
            ExistingPath = Path.Combine(ExpectedBatchFolder(), "Informe de notificaciones FP-2026-11-003.xlsx"),
        };
        RecordingFolderOpener opener = new() { Result = false };
        RecordingConfirmationDialog confirmation = new();

        using HistoryViewModel viewModel = CreateViewModel(
            query,
            report,
            opener,
            confirmation,
            ConfiguredOutputFolder(),
            new StubRecipientList());

        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        await row.DownloadReportCommand!.ExecuteAsync(null);

        (string title, string message) = Assert.Single(confirmation.Acknowledged);

        Assert.Contains(ExpectedBatchFolder(), message, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(title));

        // S126: la ruta viaja como un argumento aparte, sin comillas embebidas en una línea de comandos.
        string quoted = Path.Combine(ExpectedBatchFolder(), "lote \"7\"");

        Assert.Equal(new[] { quoted }, FolderOpener.BuildStartInfo(quoted).ArgumentList);
        Assert.Equal(string.Empty, FolderOpener.BuildStartInfo(quoted).Arguments);
    }

    [Fact]
    public void The_report_service_finds_the_already_written_report_without_creating_anything()
    {
        using TempDirectory folder = new();
        CountingNotificationReportWriter writer = new();
        NotificationReportService service = new(writer);

        Assert.Null(service.FindExistingPath(BatchCode, CreatedAt, folder.Path));
        Assert.Null(service.FindExistingPath(BatchCode, CreatedAt, outputFolder: null));

        NotificationReportResult result = service.Generate(new NotificationReportRequest(
            BatchCode,
            2026,
            11,
            folder.Path,
            new[] { Recipient() },
            CreatedAt));

        Assert.True(result.Written);
        Assert.Equal(
            Path.Combine(folder.Path, "2026", "NOVIEMBRE", "22", BatchCode, $"Informe de notificaciones {BatchCode}.xlsx"),
            result.Path);

        string? found = service.FindExistingPath(BatchCode, CreatedAt, folder.Path);

        Assert.Equal(result.Path, found);
        Assert.True(File.Exists(found));
        Assert.Equal(1, writer.Writes);
    }

    [Fact]
    public async Task The_history_row_refresh_never_generates_or_opens_anything_on_its_own()
    {
        StubHistoryQuery query = new(() => [Entry(7, BatchCode)]);
        StubNotificationReportService report = new();
        RecordingFolderOpener opener = new();
        RecordingConfirmationDialog confirmation = new();

        using HistoryViewModel viewModel = CreateViewModel(
            query,
            report,
            opener,
            confirmation,
            ConfiguredOutputFolder(),
            new StubRecipientList());

        await RefreshAsync(viewModel);

        Assert.Empty(report.Requests);
        Assert.Empty(report.Lookups);
        Assert.Empty(opener.Opened);
        Assert.Empty(confirmation.Confirmed);
        Assert.Empty(confirmation.Acknowledged);
    }

    [Fact]
    public async Task A_report_failure_tells_the_analyst_what_happened_without_naming_the_exception()
    {
        RecordingConfirmationDialog confirmation = new();
        using HistoryViewModel viewModel = RowForReport(new StubNotificationReportService { ThrowOnGenerate = true }, confirmation);

        await RefreshAsync(viewModel);
        await Assert.Single(viewModel.Batches).DownloadReportCommand!.ExecuteAsync(null);

        Assert.Contains(BatchCode, Assert.Single(confirmation.Acknowledged).Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", confirmation.Acknowledged[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_quick_clicks_on_the_excel_button_generate_the_report_only_once()
    {
        StubNotificationReportService report = new() { HoldGeneration = true };
        using HistoryViewModel viewModel = RowForReport(report, new RecordingConfirmationDialog());

        await RefreshAsync(viewModel);
        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Task first = row.DownloadReportCommand!.ExecuteAsync(null);
        Assert.True(report.Entered.Wait(TimeSpan.FromSeconds(5)), "El informe no empezó a generarse a tiempo.");
        Assert.False(row.DownloadReportCommand.CanExecute(null));

        Task second = row.DownloadReportCommand.ExecuteAsync(null);
        report.Release.Set();
        await Task.WhenAll(first, second);

        Assert.Single(report.Requests);
        Assert.True(row.DownloadReportCommand.CanExecute(null));
    }

    private static HistoryViewModel RowForReport(StubNotificationReportService report, RecordingConfirmationDialog dialog) =>
        CreateViewModel(new StubHistoryQuery(() => [Entry(7, BatchCode)]), report, new RecordingFolderOpener(), dialog,
            ConfiguredOutputFolder(), new StubRecipientList());

    private static HistoryViewModel CreateViewModel(
        StubHistoryQuery query,
        StubNotificationReportService report,
        RecordingFolderOpener opener,
        RecordingConfirmationDialog confirmation,
        StubConfigurationStore? configuration = null,
        StubRecipientList? recipients = null) =>
        new(
            query,
            configuration: configuration ?? new StubConfigurationStore(),
            notificationReport: report,
            folderOpener: opener,
            recipients: recipients ?? new StubRecipientList(),
            confirmation: confirmation,
            stateQuery: new StubBatchStateQuery(CreatedAt));

    private static StubConfigurationStore ConfiguredOutputFolder()
    {
        StubConfigurationStore store = new();
        store.Text[AppConfigurationKeys.OutputFolder] = OutputFolder;

        return store;
    }

    /// <summary>
    /// S143: la carpeta del lote del Historial sale de su fecha de creación —año, mes en letras y día— y de su
    /// código, no del mes del período.
    /// </summary>
    private static string ExpectedBatchFolder() =>
        Path.Combine(OutputFolder, "2026", "NOVIEMBRE", "22", BatchCode);

    private static BatchRecipient Recipient() => new()
    {
        BatchId = 7,
        Cedula = "8123456",
        FullName = "Ana María",
        Email = "ana@ejemplo.test",
        PdfStatus = PdfStatus.GENERADO,
        SendStatus = SendStatus.ENVIADO,
        ConfirmedAtUtc = new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc),
    };
}

/// <summary>Informe de mentira: anota el pedido y responde como el servicio real, sin tocar el disco.</summary>
internal sealed class StubNotificationReportService : INotificationReportService
{
    internal List<NotificationReportRequest> Requests { get; } = new();

    internal List<string?> Lookups { get; } = new();

    /// <summary>Ruta del informe que ya existe en la carpeta del lote; nula si todavía no está escrito.</summary>
    internal string? ExistingPath { get; set; }

    internal bool ThrowOnGenerate { get; set; }

    internal bool HoldGeneration { get; set; }

    internal ManualResetEventSlim Entered { get; } = new(false);

    internal ManualResetEventSlim Release { get; } = new(false);

    public string FileName(string batchCode) => $"Informe de notificaciones {batchCode}.xlsx";

    public string? FindExistingPath(string batchCode, DateTime batchCreatedAtUtc, string? outputFolder)
    {
        Lookups.Add(outputFolder);

        return string.IsNullOrWhiteSpace(outputFolder) ? null : ExistingPath;
    }

    public NotificationReportResult Generate(NotificationReportRequest request)
    {
        Requests.Add(request);

        if (HoldGeneration)
        {
            Entered.Set();
            Release.Wait(TimeSpan.FromSeconds(10));
        }

        if (ThrowOnGenerate)
        {
            throw new InvalidOperationException("La carpeta de salida no está disponible.");
        }

        NotificationReport report = NotificationReportData.Build(request.BatchCode, request.Recipients);
        string fileName = FileName(request.BatchCode);

        if (string.IsNullOrWhiteSpace(request.OutputFolder))
        {
            return new NotificationReportResult(report, fileName, Path: null, Written: false);
        }

        string folder = BatchFolderResolver.BatchFolder(
            request.OutputFolder.Trim(),
            request.BatchCreatedAtUtc.ToLocalTime(),
            request.BatchCode);

        return new NotificationReportResult(report, fileName, Path.Combine(folder, fileName), Written: true);
    }
}

/// <summary>
/// Consulta de estado de mentira: devuelve el lote con la fecha de creación que la prueba indique, que es la que
/// resuelve la carpeta del lote (S143), sin abrir ninguna base.
/// </summary>
internal sealed class StubBatchStateQuery(DateTime createdAtUtc) : IBatchStateQuery
{
    public Task<BatchStateSnapshot?> GetBatchAsync(int batchId, CancellationToken cancellationToken = default) =>
        Task.FromResult<BatchStateSnapshot?>(new BatchStateSnapshot(
            batchId,
            "LOT-000",
            2026,
            11,
            BatchStatus.COMPLETADO,
            createdAtUtc,
            "analista",
            []));

    public Task<BatchStateSnapshot?> GetActiveBatchAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<BatchStateSnapshot?>(null);

    public Task<IReadOnlyList<BatchSummary>> ListBatchesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BatchSummary>>([]);

    public Task<RecoverableExecution?> FindResumableAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<RecoverableExecution?>(null);

    public Task<PlanillaRestorePoint?> FindPlanillaRestoreAsync(
        int executionId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<PlanillaRestorePoint?>(null);
}

/// <summary>Escritor del informe que sólo cuenta las escrituras y anota la ruta pedida.</summary>
internal sealed class CountingNotificationReportWriter : INotificationReportWriter
{
    internal int Writes { get; private set; }

    internal string? Path { get; private set; }

    public void Write(string path, NotificationReport report)
    {
        Writes++;
        Path = path;
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "informe");
    }
}

/// <summary>
/// Confirmación modal de mentira: contesta lo que diga la prueba y anota cada aviso, sin abrir ventanas.
/// </summary>
internal sealed class RecordingConfirmationDialog : IConfirmationDialog
{
    internal bool Answer { get; set; } = true;

    internal List<(string Title, string Message)> Confirmed { get; } = new();

    internal List<(string Title, string Message)> Acknowledged { get; } = new();

    internal Action? OnConfirm { get; set; }

    public bool Confirm(string title, string message)
    {
        Confirmed.Add((title, message));
        OnConfirm?.Invoke();

        return Answer;
    }

    public void Acknowledge(string title, string message) => Acknowledged.Add((title, message));
}
