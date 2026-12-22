using System.IO;
using System.Text.RegularExpressions;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Excel;
using FonPrebel.Infrastructure.Pdf;
using FonPrebel.Tests.Logging;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S143 (§2.12.1, §2.12.2, §2.28 r9 y r15 y §3 Fases 2, 3 y 5): todo lo que produce una ejecución —los PDFs, el
/// Excel de respaldo de la PLANILLA y el informe de notificaciones— se guarda en una sola carpeta,
/// <c>&lt;raíz&gt;\AAAA\MES\DÍA\CÓDIGO DEL LOTE</c>, con el año, el mes en letras y el día sin ceros de la fecha de
/// creación del lote. Los descartados usan la misma estructura bajo su propia raíz.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionPeriodFoldersTests
{
    /// <summary>Los doce meses en español y en mayúsculas, escritos acá a propósito: la prueba no copia la tabla del producto.</summary>
    private static readonly string[] MonthFolders =
    [
        "ENERO", "FEBRERO", "MARZO", "ABRIL", "MAYO", "JUNIO",
        "JULIO", "AGOSTO", "SEPTIEMBRE", "OCTUBRE", "NOVIEMBRE", "DICIEMBRE",
    ];

    /// <summary>
    /// §3 Fase 3 paso 4 y §2.12.2: cada PDF va a la carpeta del día en que se creó el lote, con el mes en letras y
    /// su código, y el documento se arma con el período de la hoja de la PLANILLA para su título.
    /// </summary>
    [Fact]
    public async Task Pdfs_use_the_batch_creation_day_for_the_folder_and_the_sheet_period_for_the_title()
    {
        CapturingPdfReports reports = new();
        // S156 r4: la BASE (AGOSTO) y la PLANILLA deben ser del mismo mes; el periodo sigue saliendo de la hoja.
        using ExecutionPdfFixture fixture = new(
            reports: reports,
            withIncompleteRetiree: false,
            planillaSheet: "AGOSTO 2026");

        await fixture.RunAsync();

        (string code, DateTime createdAtUtc) = await LatestBatchAsync(fixture);
        string expectedPdf = Path.Combine(
            ExpectedFolder(fixture.OutputFolder, createdAtUtc, code),
            ExecutionPdfFixture.CompleteFullName + ".pdf");

        Assert.True(File.Exists(expectedPdf), $"El PDF tiene que quedar en la carpeta del día del lote: {expectedPdf}");
        Assert.Single(Directory.GetFiles(fixture.OutputFolder, "*.pdf", SearchOption.AllDirectories));

        PdfReportDocument document = Assert.Single(reports.Documents);

        Assert.Equal(2026, document.PeriodYear);
        Assert.Equal(8, document.PeriodMonth);

        BatchRecipient recipient = await fixture.ReadRecipientAsync(ExecutionPdfFixture.CompleteCedula);

        Assert.Equal(PdfStatus.GENERADO, recipient.PdfStatus);
        Assert.Equal(expectedPdf, recipient.PdfPath);
    }

    /// <summary>
    /// §2.12.1 y §2.28 r15: el respaldo de la PLANILLA queda en la misma carpeta del lote que los PDFs, conservando
    /// su nombre y su formato; ya no se abre una carpeta <c>Respaldo</c> junto a la PLANILLA.
    /// </summary>
    [Fact]
    public async Task The_backup_goes_in_the_same_batch_folder_with_the_same_name()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.RunAsync();

        (string code, DateTime createdAtUtc) = await LatestBatchAsync(fixture);
        string batchFolder = ExpectedFolder(fixture.OutputFolder, createdAtUtc, code);
        string backup = Assert.Single(Directory.GetFiles(batchFolder, "*.xlsx"));

        Assert.Matches(
            new Regex(@"^PLANILLA DE COBROS 2026 - \d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2}\.xlsx$"),
            Path.GetFileName(backup));
        Assert.False(Directory.Exists(Path.Combine(Path.GetDirectoryName(fixture.PlanillaPath)!, "Respaldo")));
    }

    /// <summary>
    /// S143: los cuatro destinos de un lote —los PDFs, el respaldo, el informe y los descartados— salen de la
    /// <b>misma</b> carpeta calculada desde el lote: mismo año, mismo mes en letras, mismo día y mismo código.
    /// </summary>
    [Fact]
    public async Task The_pdfs_the_backup_the_report_and_the_discarded_folder_share_the_same_batch_folder()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.RunAsync();

        (string code, DateTime createdAtUtc) = await LatestBatchAsync(fixture);
        string batchFolder = ExpectedFolder(fixture.OutputFolder, createdAtUtc, code);

        NotificationReportService service = new(new NotificationReportWorkbookWriter());
        NotificationReportResult report = service.Generate(new NotificationReportRequest(
            code,
            2026,
            8,
            fixture.OutputFolder,
            [],
            createdAtUtc));

        Assert.True(report.Written);
        Assert.Equal(Path.Combine(batchFolder, $"Informe de notificaciones {code}.xlsx"), report.Path);
        Assert.True(File.Exists(report.Path));

        string[] files = Directory.GetFiles(batchFolder);

        Assert.Contains(files, path => path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(files, path => Path.GetFileName(path).StartsWith("PLANILLA DE COBROS 2026 - ", StringComparison.Ordinal));
        Assert.Contains(files, path => Path.GetFileName(path) == $"Informe de notificaciones {code}.xlsx");

        // Los descartados repiten la estructura del lote bajo su propia raíz.
        DateTime local = createdAtUtc.ToLocalTime();
        string discarded = Path.Combine(
            fixture.OutputFolder,
            DiscardedFolderPolicy.DefaultFolderName,
            local.Year.ToString("0000"),
            MonthFolders[local.Month - 1],
            local.Day.ToString(),
            code);

        Assert.Equal(discarded, fixture.DiscardedBatchFolder);
    }

    /// <summary>
    /// §2.28 r9 y S143: al cancelar sólo se mueven los PDFs de esta corrida a la carpeta del lote descartado
    /// —<c>Descartados\AAAA\MES\DÍA\CÓDIGO</c>— y la copia de evidencia de la PLANILLA queda en esa misma carpeta.
    /// </summary>
    [Fact]
    public async Task Discard_moves_only_this_runs_pdfs_and_keeps_the_evidence_in_the_discarded_batch_folder()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports, withIncompleteRetiree: false);

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        (string code, DateTime createdAtUtc) = await LatestBatchAsync(fixture);
        string sourcePdf = Path.Combine(
            ExpectedFolder(fixture.OutputFolder, createdAtUtc, code),
            ExecutionPdfFixture.CompleteFullName + ".pdf");
        string discardedFolder = Path.Combine(
            fixture.OutputFolder,
            DiscardedFolderPolicy.DefaultFolderName,
            YearFolder(createdAtUtc),
            MonthFolder(createdAtUtc),
            DayFolder(createdAtUtc),
            code);
        string discardedPdf = Path.Combine(discardedFolder, ExecutionPdfFixture.CompleteFullName + ".pdf");

        Assert.True(File.Exists(discardedPdf), $"El PDF de la corrida no quedó en la carpeta del lote descartado: {discardedPdf}");
        Assert.False(File.Exists(sourcePdf), "El PDF de la corrida no puede seguir en la carpeta de su lote.");
        Assert.Equal(discardedFolder, fixture.DiscardedBatchFolder);

        string planillaCopy = Assert.Single(Directory.GetFiles(discardedFolder, "*.xlsx"));

        Assert.StartsWith("PLANILLA DE COBROS 2026 - ", Path.GetFileName(planillaCopy), StringComparison.Ordinal);

        using AppDbContext context = fixture.Context();
        int batchId = (await context.Batches.SingleAsync()).Id;
        BatchRecipient recipient = await context.BatchRecipients
            .SingleAsync(row => row.BatchId == batchId && row.Cedula == ExecutionPdfFixture.CompleteCedula);

        Assert.Equal(PdfStatus.DESCARTADO, recipient.PdfStatus);
        Assert.Equal(discardedPdf, recipient.PdfPath);
    }

    /// <summary>
    /// S143 (§2.28 r9): cada lote tiene su día y su código, así que dos descartes del mismo día caen en carpetas
    /// distintas y ya no hace falta enumerar el mes con <c> (1)</c>, <c> (2)</c>… El primero no se toca.
    /// </summary>
    [Fact]
    public async Task Two_discarded_batches_of_the_same_day_have_their_own_folder_without_enumerating_the_day()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports, withIncompleteRetiree: false);

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);
        await fixture.RunAsync();

        string firstCode = fixture.BatchCode;
        string firstFolder = fixture.DiscardedBatchFolder;
        string firstName = ExecutionPdfFixture.CompleteFullName + ".pdf";

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);
        await fixture.RunAsync();

        string secondCode = fixture.BatchCode;
        string secondFolder = fixture.DiscardedBatchFolder;

        Assert.NotEqual(firstCode, secondCode);
        Assert.NotEqual(firstFolder, secondFolder);
        Assert.Equal(Path.GetDirectoryName(firstFolder), Path.GetDirectoryName(secondFolder));
        Assert.True(File.Exists(Path.Combine(firstFolder, firstName)), "El descartado de la primera corrida no se toca.");
        Assert.True(File.Exists(Path.Combine(secondFolder, firstName)));
        Assert.Single(Directory.GetFiles(firstFolder, "*.xlsx"));
        Assert.Single(Directory.GetFiles(secondFolder, "*.xlsx"));
        Assert.DoesNotContain("(1)", firstFolder, StringComparison.Ordinal);
        Assert.DoesNotContain("(2)", secondFolder, StringComparison.Ordinal);
    }

    /// <summary>
    /// S143: el día de la carpeta es el de la <b>fecha de creación del lote</b> y no el de la hora en que se escribe
    /// cada archivo: un lote creado el 31 de diciembre guarda su informe en <c>2026\DICIEMBRE\31</c> aunque se
    /// escriba en enero.
    /// </summary>
    [Fact]
    public async Task A_batch_created_on_december_31_keeps_its_report_in_december_when_written_in_january()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.RunAsync();

        DateTime createdLocal = new(2026, 12, 31, 23, 50, 0, DateTimeKind.Local);
        string code;

        using (AppDbContext context = fixture.Context())
        {
            Batch batch = await context.Batches.OrderBy(item => item.Id).LastAsync();
            batch.CreatedAtUtc = createdLocal.ToUniversalTime();
            await context.SaveChangesAsync();
            code = batch.Code;
        }

        NotificationReportService service = new(new NotificationReportWorkbookWriter());
        NotificationReportResult report = service.Generate(new NotificationReportRequest(
            code,
            2026,
            12,
            fixture.OutputFolder,
            [],
            createdLocal.ToUniversalTime(),
            new DateTime(2027, 1, 2, 9, 0, 0, DateTimeKind.Local)));

        string expected = Path.Combine(
            fixture.OutputFolder,
            "2026",
            "DICIEMBRE",
            "31",
            code,
            $"Informe de notificaciones {code}.xlsx");

        Assert.Equal(expected, report.Path);
        Assert.True(File.Exists(expected));
        Assert.Equal("diciembre de 2026", report.Report.PeriodLabel);
    }

    /// <summary>El lote más reciente de la base, con su código y su fecha de creación en UTC.</summary>
    private static async Task<(string Code, DateTime CreatedAtUtc)> LatestBatchAsync(ExecutionPdfFixture fixture)
    {
        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.OrderBy(item => item.Id).LastAsync();

        return (batch.Code, batch.CreatedAtUtc);
    }

    /// <summary>Carpeta del lote esperada, calculada en la prueba con su propia tabla de meses.</summary>
    private static string ExpectedFolder(string root, DateTime createdAtUtc, string code) =>
        Path.Combine(root, YearFolder(createdAtUtc), MonthFolder(createdAtUtc), DayFolder(createdAtUtc), code);

    private static string YearFolder(DateTime createdAtUtc) =>
        createdAtUtc.ToLocalTime().Year.ToString("0000");

    private static string MonthFolder(DateTime createdAtUtc) =>
        MonthFolders[createdAtUtc.ToLocalTime().Month - 1];

    private static string DayFolder(DateTime createdAtUtc) =>
        createdAtUtc.ToLocalTime().Day.ToString();
}

/// <summary>Generador de PDFs que guarda el documento recibido para poder afirmar el período con el que se armó.</summary>
internal sealed class CapturingPdfReports : IPdfReportBuilder
{
    private readonly PdfReportBuilder _inner = new();

    internal List<PdfReportDocument> Documents { get; } = [];

    public byte[] Build(PdfReportDocument document)
    {
        lock (Documents)
        {
            Documents.Add(document);
        }

        return _inner.Build(document);
    }
}
