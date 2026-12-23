using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.History;
using static FonPrebel.Tests.History.HistoryTestData;

namespace FonPrebel.Tests.History;

/// <summary>
/// S158 (spec 0.56, §2.12.2 y §2.31): el botón «descargar reporte» del Historial se habilita con el informe de
/// verdad en el disco. Se mira la ruta de informes configurada en cada carga y cada refresco: sin archivo el botón
/// está inactivo con su motivo, y en cuanto el informe existe y está terminado el botón queda activo y abre la
/// carpeta del informe. Nada de esto genera el informe.
/// </summary>
public sealed class HistoryReportAvailabilityTests
{
    private const string BatchCode = "FP-2026-11-003";
    private static readonly DateTime CreatedAt = new(2026, 11, 22, 9, 30, 0, DateTimeKind.Local);

    [Fact]
    public async Task The_download_button_turns_active_only_when_the_report_file_exists_on_disk()
    {
        using TempDirectory reports = new();
        StubConfigurationStore configuration = new();
        configuration.Text[AppConfigurationKeys.ReportsFolder] = reports.Path;

        NotificationReportService service = new(new NotificationReportWorkbookWriter());
        RecordingFolderOpener opener = new();

        // S164: la app busca el informe en la subcarpeta «Reportes» de la ruta configurada; el informe de la
        // prueba se escribe ahí mismo, con la estructura del lote.
        string reportsRoot = Path.Combine(reports.Path, BatchFolderResolver.ReportsFolderName);

        using HistoryViewModel viewModel = new(
            new StubHistoryQuery(() => [Entry(7, BatchCode)]),
            configuration: configuration,
            notificationReport: service,
            folderOpener: opener,
            confirmation: new RecordingConfirmationDialog(),
            stateQuery: new StubBatchStateQuery(CreatedAt));

        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        // Sin informe en disco: inactivo y con el motivo a la vista.
        Assert.False(row.HasReport);
        Assert.False(row.DownloadReportCommand!.CanExecute(null));
        Assert.Contains("todavía no está listo", row.ReportToolTip, StringComparison.OrdinalIgnoreCase);

        // El informe aparece donde la app lo busca: dentro de «Reportes», con la estructura del lote.
        NotificationReportResult written = service.Generate(new NotificationReportRequest(
            BatchCode,
            2026,
            11,
            reportsRoot,
            [Recipient()],
            CreatedAt));

        Assert.True(written.Written);
        Assert.True(File.Exists(written.Path));
        Assert.StartsWith(reports.Path, written.Path!, StringComparison.OrdinalIgnoreCase);

        // El refresco lo mira al disco y habilita el botón.
        await RefreshAsync(viewModel);

        row = Assert.Single(viewModel.Batches);

        Assert.True(row.HasReport);
        Assert.True(row.DownloadReportCommand!.CanExecute(null));
        Assert.Equal($"Descargar reporte del lote {BatchCode}", row.ReportToolTip);

        // Y al pulsarlo se abre la carpeta de la ruta de informes, sin generar nada.
        await row.DownloadReportCommand.ExecuteAsync(null);

        Assert.Equal(Path.GetDirectoryName(written.Path!), Assert.Single(opener.Opened));
    }

    /// <summary>
    /// S163 (spec 0.59, reglas 1 y 3): sin ruta de reportes configurada, la fila busca el informe en la subcarpeta
    /// <c>Reportes</c> de la carpeta de salida configurada; cuando el informe existe ahí, el botón queda activo.
    /// </summary>
    [Fact]
    public async Task Without_a_reports_folder_the_row_looks_the_report_up_in_the_outputs_Reportes_folder()
    {
        StubConfigurationStore configuration = new();
        configuration.Text[AppConfigurationKeys.OutputFolder] = @"C:\Salida";

        StubNotificationReportService report = new()
        {
            ExistingPath = Path.Combine(
                @"C:\Salida",
                "Reportes",
                "2026",
                "NOVIEMBRE",
                "22",
                BatchCode,
                $"Informe de notificaciones {BatchCode}.xlsx"),
        };

        using HistoryViewModel viewModel = new(
            new StubHistoryQuery(() => [Entry(7, BatchCode)]),
            configuration: configuration,
            notificationReport: report,
            folderOpener: new RecordingFolderOpener(),
            confirmation: new RecordingConfirmationDialog(),
            stateQuery: new StubBatchStateQuery(CreatedAt));

        await RefreshAsync(viewModel);

        HistoryBatchRow row = Assert.Single(viewModel.Batches);

        // La fila consultó la subcarpeta «Reportes» de la raíz de salida y ahí encontró el informe.
        Assert.Contains(Path.Combine(@"C:\Salida", "Reportes"), report.Lookups);
        Assert.True(row.HasReport);
        Assert.True(row.DownloadReportCommand!.CanExecute(null));
        Assert.Equal($"Descargar reporte del lote {BatchCode}", row.ReportToolTip);
    }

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
