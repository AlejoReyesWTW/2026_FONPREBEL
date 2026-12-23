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
/// S121 (T69), S130 y S158 (spec 0.56, §2.12.2 y §2.31): la fila del Historial ofrece el botón de Excel con el
/// texto emergente «Descargar reporte del lote &lt;código&gt;» cuando el informe ya existe y está terminado.
/// Mientras el informe no esté listo el botón queda <b>inactivo</b> con su motivo, y la fila <b>nunca genera</b> el
/// informe bajo demanda: sólo abre la carpeta de la ruta de informes donde el informe ya está escrito.
/// </summary>
public sealed class HistoryReportActionsTests
{
    private const string BatchCode = "FP-2026-11-003";
    private const string ReportsFolder = @"C:\Informes";

    /// <summary>
    /// Fecha de creación del lote en la base: con ella —y no con el mes del período— se resuelve su carpeta (S143).
    /// Va en hora local para que la prueba no dependa de la zona horaria del equipo.
    /// </summary>
    private static readonly DateTime CreatedAt = new(2026, 11, 22, 9, 30, 0, DateTimeKind.Local);

    /// <summary>
    /// S121 y S158: con el informe ya escrito, la fila muestra el texto emergente de descarga con el código de su
    /// lote y el botón queda activo.
    /// </summary>
    [Fact]
    public async Task A_row_with_a_finished_report_exposes_the_excel_action_with_the_tooltip_of_its_batch()
    {
        StubHistoryQuery query = new(() => [Entry(7, BatchCode)]);
        StubNotificationReportService report = new() { ExistingPath = ExpectedReportPath() };
        RecordingFolderOpener opener = new();
        RecordingConfirmationDialog confirmation = new();

        using HistoryViewModel viewModel = CreateViewModel(
            query,
            report,
            opener,
            confirmation,
            ConfiguredReportsFolder());

        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Assert.Equal("Descargar reporte del lote FP-2026-11-003", row.ReportToolTip);
        Assert.NotNull(row.DownloadReportCommand);
        Assert.True(row.HasReport);
        Assert.True(row.DownloadReportCommand.CanExecute(null));
    }

    /// <summary>
    /// S158 (§2.12.2): mientras el informe no exista el botón está inactivo y su texto emergente dice el motivo.
    /// La consulta se hace al disco, en la ruta de informes.
    /// </summary>
    [Fact]
    public async Task While_the_report_is_not_ready_the_excel_button_is_disabled_and_says_why()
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
            ConfiguredReportsFolder());

        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Assert.False(row.HasReport);
        Assert.False(row.DownloadReportCommand!.CanExecute(null));
        Assert.Contains("todavía no está listo", row.ReportToolTip, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(BatchCode, row.ReportToolTip, StringComparison.Ordinal);
        Assert.Contains(ExpectedReportsRoot(), report.Lookups);
        Assert.Empty(report.Requests);
    }

    /// <summary>
    /// S158: con el informe escrito y terminado, pulsar el botón abre la carpeta de la ruta de informes donde el
    /// informe ya estaba; no se genera nada y la lista de personas ni se consulta.
    /// </summary>
    [Fact]
    public async Task Downloading_an_existing_report_opens_the_reports_folder_and_never_generates_anything()
    {
        StubHistoryQuery query = new(() => [Entry(7, BatchCode)]);
        StubNotificationReportService report = new() { ExistingPath = ExpectedReportPath() };
        RecordingFolderOpener opener = new();
        RecordingConfirmationDialog confirmation = new();
        StubRecipientList recipients = new();

        using HistoryViewModel viewModel = CreateViewModel(
            query,
            report,
            opener,
            confirmation,
            ConfiguredReportsFolder(),
            recipients);

        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Assert.True(row.DownloadReportCommand!.CanExecute(null));

        await row.DownloadReportCommand.ExecuteAsync(null);

        Assert.Empty(report.Requests);
        Assert.Empty(recipients.Batches);
        Assert.Equal(ExpectedReportFolder(), Assert.Single(opener.Opened));
        Assert.Empty(confirmation.Acknowledged);
    }

    /// <summary>
    /// S163: sin ruta de reportes ni carpeta de salida configuradas, el informe del lote se busca en la subcarpeta
    /// <c>Reportes</c> de la salida local de la aplicación; como no hay informe escrito, el botón queda inactivo y
    /// su motivo lo dice, sin intentar escribir nada y sin avisar de que falta una carpeta de configuración.
    /// </summary>
    [Fact]
    public async Task Without_the_reports_folder_the_excel_button_stays_disabled_and_explains_it()
    {
        StubHistoryQuery query = new(() => [Entry(7, BatchCode)]);
        StubNotificationReportService report = new();
        RecordingFolderOpener opener = new();
        RecordingConfirmationDialog confirmation = new();

        using HistoryViewModel viewModel = CreateViewModel(query, report, opener, confirmation);
        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Assert.False(row.HasReport);
        Assert.False(row.DownloadReportCommand!.CanExecute(null));
        Assert.Contains("todavía no está listo", row.ReportToolTip, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(LocalReportesFolder(), report.Lookups);

        await row.DownloadReportCommand.ExecuteAsync(null);

        (string title, string message) = Assert.Single(confirmation.Acknowledged);

        Assert.Contains("todavía no está listo", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("carpeta de informes", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("falta", message, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(title));
        Assert.Empty(report.Requests);
        Assert.Empty(opener.Opened);
    }

    /// <summary>
    /// S163: la salida local de la aplicación es la raíz cuando no hay carpeta de salida configurada; los reportes
    /// van en su subcarpeta <c>Reportes</c>.
    /// </summary>
    private static string LocalReportesFolder() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FonPrebel",
        "Salida",
        "Reportes");

    /// <summary>
    /// S158: si el informe no llegó a existir, pulsar el botón no lo genera: avisa que todavía no está listo y no
    /// toca nada del lote.
    /// </summary>
    [Fact]
    public async Task Asking_for_a_report_that_does_not_exist_tells_the_analyst_and_does_not_generate_it()
    {
        StubHistoryQuery query = new(() => [Entry(7, BatchCode)]);
        StubNotificationReportService report = new();
        RecordingFolderOpener opener = new();
        RecordingConfirmationDialog confirmation = new();
        StubRecipientList recipients = new();

        using HistoryViewModel viewModel = CreateViewModel(
            query,
            report,
            opener,
            confirmation,
            ConfiguredReportsFolder(),
            recipients);

        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        await row.DownloadReportCommand!.ExecuteAsync(null);

        Assert.Empty(report.Requests);
        Assert.Empty(recipients.Batches);
        Assert.Empty(opener.Opened);

        (string title, string message) = Assert.Single(confirmation.Acknowledged);

        Assert.Contains(BatchCode, message, StringComparison.Ordinal);
        Assert.Contains("todavía no está listo", message, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(title));
    }

    /// <summary>
    /// S121 y S158: una carpeta de la ruta de informes que no se puede abrir se avisa con la ruta, sin romper la
    /// fila ni lanzar excepciones sin controlar.
    /// </summary>
    [Fact]
    public async Task A_folder_that_cannot_be_opened_is_reported_without_breaking_the_row()
    {
        StubHistoryQuery query = new(() => [Entry(7, BatchCode)]);
        StubNotificationReportService report = new() { ExistingPath = ExpectedReportPath() };
        RecordingFolderOpener opener = new() { Result = false };
        RecordingConfirmationDialog confirmation = new();

        using HistoryViewModel viewModel = CreateViewModel(
            query,
            report,
            opener,
            confirmation,
            ConfiguredReportsFolder(),
            new StubRecipientList());

        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        await row.DownloadReportCommand!.ExecuteAsync(null);

        (string title, string message) = Assert.Single(confirmation.Acknowledged);

        Assert.Contains(ExpectedReportFolder(), message, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(title));

        // S126: la ruta viaja como un argumento aparte, sin comillas embebidas en una línea de comandos.
        string quoted = Path.Combine(ExpectedReportFolder(), "lote \"7\"");

        Assert.Equal(new[] { quoted }, FolderOpener.BuildStartInfo(quoted).ArgumentList);
        Assert.Equal(string.Empty, FolderOpener.BuildStartInfo(quoted).Arguments);
    }

    /// <summary>
    /// S158: el servicio encuentra el informe ya escrito en la ruta de informes sin crear ni modificar nada, y no
    /// lo busca en otra parte.
    /// </summary>
    [Fact]
    public void The_report_service_finds_the_already_written_report_without_creating_anything()
    {
        using TempDirectory folder = new();
        CountingNotificationReportWriter writer = new();
        NotificationReportService service = new(writer);

        Assert.Null(service.FindExistingPath(BatchCode, CreatedAt, folder.Path));
        Assert.Null(service.FindExistingPath(BatchCode, CreatedAt, reportsFolder: null));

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

    /// <summary>
    /// S158: el refresco de la página consulta si el informe existe —para habilitar o no el botón— y nunca genera
    /// ni abre nada por su cuenta.
    /// </summary>
    [Fact]
    public async Task The_history_row_refresh_looks_the_report_up_and_never_generates_or_opens_anything()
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
            ConfiguredReportsFolder(),
            new StubRecipientList());

        await RefreshAsync(viewModel);

        Assert.NotEmpty(report.Lookups);
        Assert.Empty(report.Requests);
        Assert.Empty(opener.Opened);
        Assert.Empty(confirmation.Confirmed);
        Assert.Empty(confirmation.Acknowledged);
    }

    /// <summary>
    /// S158: volver a pulsar el botón de un informe que no está listo no genera nada ni lanza excepciones; la fila
    /// sigue en su lugar y avisa con palabras, sin nombres de excepciones.
    /// </summary>
    [Fact]
    public async Task A_lookup_that_fails_tells_the_analyst_what_happened_without_naming_the_exception()
    {
        RecordingConfirmationDialog confirmation = new();
        StubNotificationReportService report = new() { ThrowOnLookup = true };
        using HistoryViewModel viewModel = RowForReport(report, confirmation);

        await RefreshAsync(viewModel);
        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Assert.False(row.DownloadReportCommand!.CanExecute(null));

        await row.DownloadReportCommand.ExecuteAsync(null);

        Assert.Empty(report.Requests);
        Assert.Contains(BatchCode, Assert.Single(confirmation.Acknowledged).Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", confirmation.Acknowledged[0].Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// S158: el botón no se puede ejecutar dos veces por dos clics seguidos mientras el informe no está listo: no
    /// hay ninguna generación detrás que se pueda duplicar.
    /// </summary>
    [Fact]
    public async Task Two_quick_clicks_on_a_disabled_excel_button_generate_nothing()
    {
        StubNotificationReportService report = new();
        using HistoryViewModel viewModel = RowForReport(report, new RecordingConfirmationDialog());

        await RefreshAsync(viewModel);
        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        Assert.False(row.DownloadReportCommand!.CanExecute(null));

        await row.DownloadReportCommand.ExecuteAsync(null);
        await row.DownloadReportCommand.ExecuteAsync(null);

        Assert.Empty(report.Requests);
        Assert.False(row.DownloadReportCommand.CanExecute(null));
    }

    private static HistoryViewModel RowForReport(StubNotificationReportService report, RecordingConfirmationDialog dialog) =>
        CreateViewModel(new StubHistoryQuery(() => [Entry(7, BatchCode)]), report, new RecordingFolderOpener(), dialog,
            ConfiguredReportsFolder(), new StubRecipientList());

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

    private static StubConfigurationStore ConfiguredReportsFolder()
    {
        StubConfigurationStore store = new();
        store.Text[AppConfigurationKeys.ReportsFolder] = ReportsFolder;

        return store;
    }

    /// <summary>
    /// S143, S158 y S164: la carpeta del informe del Historial sale de su fecha de creación —año, mes en letras y
    /// día— y de su código, dentro de la subcarpeta <c>Reportes</c> de la ruta de informes (S164: la subcarpeta se
    /// crea siempre) y no de la carpeta del lote.
    /// </summary>
    private static string ExpectedReportsRoot() => Path.Combine(ReportsFolder, "Reportes");

    private static string ExpectedReportFolder() =>
        Path.Combine(ExpectedReportsRoot(), "2026", "NOVIEMBRE", "22", BatchCode);

    /// <summary>Ruta del informe ya escrito que el doble de la prueba reporta como existente.</summary>
    private static string ExpectedReportPath() =>
        Path.Combine(ExpectedReportFolder(), $"Informe de notificaciones {BatchCode}.xlsx");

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

/// <summary>
/// Informe de mentira: anota las consultas y los pedidos de generación, sin tocar el disco. La disponibilidad del
/// informe la decide <see cref="ExistingPath"/>, que es lo que el servicio real contesta al mirar el disco.
/// </summary>
internal sealed class StubNotificationReportService : INotificationReportService
{
    internal List<NotificationReportRequest> Requests { get; } = new();

    /// <summary>Rutas de informes con las que la pantalla preguntó si el informe existe.</summary>
    internal List<string?> Lookups { get; } = new();

    /// <summary>Ruta del informe que ya existe en la ruta de informes; nula si todavía no está escrito.</summary>
    internal string? ExistingPath { get; set; }

    /// <summary>Hace fallar la consulta del informe, para probar que la fila lo avisa sin romperse.</summary>
    internal bool ThrowOnLookup { get; set; }

    public string FileName(string batchCode) => $"Informe de notificaciones {batchCode}.xlsx";

    public string? FindExistingPath(string batchCode, DateTime batchCreatedAtUtc, string? reportsFolder)
    {
        Lookups.Add(reportsFolder);

        if (ThrowOnLookup)
        {
            throw new IOException("La ruta de informes no está disponible.");
        }

        return string.IsNullOrWhiteSpace(reportsFolder) ? null : ExistingPath;
    }

    public NotificationReportResult Generate(NotificationReportRequest request)
    {
        Requests.Add(request);

        NotificationReport report = NotificationReportData.Build(request.BatchCode, request.Recipients);
        string fileName = FileName(request.BatchCode);

        if (string.IsNullOrWhiteSpace(request.ReportsFolder))
        {
            return new NotificationReportResult(
                report,
                fileName,
                Path: null,
                Written: false,
                NotificationReportService.MissingReportsFolderReason);
        }

        string folder = BatchFolderResolver.BatchFolder(
            request.ReportsFolder.Trim(),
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
