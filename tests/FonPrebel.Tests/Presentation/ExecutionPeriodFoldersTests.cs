using System.IO;
using System.Text.RegularExpressions;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Pdf;
using FonPrebel.Tests.Logging;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S83/T31 (spec 0.35, §2.12.1, §2.28 r9/r15 y §3 Fases 2 y 3): los PDFs, los respaldos y los descartados se
/// guardan en dos carpetas —año y mes en dos dígitos— con el período de la pestaña de la PLANILLA.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionPeriodFoldersTests
{
    /// <summary>
    /// §3 Fase 3 paso 4 y §2.28 r15: cada PDF va a <c>salida\año\MM</c> con el período de la hoja de la PLANILLA
    /// —no el del reloj de la corrida— y el documento se arma con ese mismo período para su título.
    /// </summary>
    [Fact]
    public async Task Pdfs_use_the_sheet_period_for_the_folder_and_the_title()
    {
        CapturingPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(
            reports: reports,
            withIncompleteRetiree: false,
            planillaSheet: "NOVIEMBRE 2025");

        await fixture.RunAsync();

        string expectedPdf = Path.Combine(
            fixture.OutputFolder,
            "2025",
            "11",
            fixture.BatchCode,
            ExecutionPdfFixture.CompleteFullName + ".pdf");

        Assert.True(File.Exists(expectedPdf), $"El PDF tiene que quedar en la carpeta del período de la hoja: {expectedPdf}");
        Assert.Single(Directory.GetFiles(fixture.OutputFolder, "*.pdf", SearchOption.AllDirectories));

        PdfReportDocument document = Assert.Single(reports.Documents);

        Assert.Equal(2025, document.PeriodYear);
        Assert.Equal(11, document.PeriodMonth);

        BatchRecipient recipient = await fixture.ReadRecipientAsync(ExecutionPdfFixture.CompleteCedula);

        Assert.Equal(PdfStatus.GENERADO, recipient.PdfStatus);
        Assert.Equal(expectedPdf, recipient.PdfPath);
    }

    /// <summary>
    /// §2.12.1 y §2.28 r15: el respaldo sigue junto a la PLANILLA, en <c>Respaldo</c>, pero dentro de año y mes,
    /// conservando el nombre y el formato de siempre.
    /// </summary>
    [Fact]
    public async Task Backups_go_inside_respaldo_year_month_with_the_same_name()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.RunAsync();

        string respaldo = Path.Combine(Path.GetDirectoryName(fixture.PlanillaPath)!, "Respaldo");
        string periodFolder = Path.Combine(respaldo, ExecutionPdfFixture.PeriodYearFolder, ExecutionPdfFixture.PeriodMonthFolder);
        string backup = Assert.Single(Directory.GetFiles(periodFolder, "*.xlsx"));

        Assert.Matches(
            new Regex(@"^PLANILLA DE COBROS 2026 - \d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2}\.xlsx$"),
            Path.GetFileName(backup));
        Assert.Empty(Directory.GetFiles(respaldo, "*.xlsx"));
    }

    /// <summary>
    /// §2.28 r9: al cancelar sólo se mueven los PDFs de esta corrida a <c>Descartados\año\MM</c>, la copia de
    /// evidencia va en esa misma carpeta y los PDFs de otras corridas quedan intactos.
    /// </summary>
    [Fact]
    public async Task Discard_moves_only_this_runs_pdfs_and_keeps_the_evidence_in_discarded_year_month()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports, withIncompleteRetiree: false);

        Directory.CreateDirectory(fixture.PeriodFolder);
        string otherPdf = Path.Combine(fixture.PeriodFolder, "9999999.pdf");
        await File.WriteAllBytesAsync(otherPdf, [0x25, 0x50, 0x44, 0x46]);

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        string sourcePdf = fixture.PdfPathFor(ExecutionPdfFixture.CompleteCedula);
        string discardedFolder = Path.Combine(
            fixture.OutputFolder,
            DiscardedFolderPolicy.DefaultFolderName,
            ExecutionPdfFixture.PeriodYearFolder,
            ExecutionPdfFixture.PeriodMonthFolder);
        string discardedPdf = Path.Combine(
            discardedFolder,
            fixture.BatchCode,
            ExecutionPdfFixture.CompleteFullName + ".pdf");

        Assert.True(File.Exists(discardedPdf), $"El PDF de la corrida no quedó en Descartados\\año\\MM\\lote: {discardedPdf}");
        Assert.False(File.Exists(sourcePdf), "El PDF de la corrida no puede seguir en la carpeta de salida.");
        Assert.True(File.Exists(otherPdf), "El PDF de otra corrida no se toca.");

        string planillaCopy = Assert.Single(Directory.GetFiles(discardedFolder, "*.xlsx"));

        Assert.Empty(Directory.GetFiles(Path.Combine(discardedFolder, fixture.BatchCode), "*.xlsx"));

        Assert.StartsWith("PLANILLA DE COBROS 2026 - ", Path.GetFileName(planillaCopy), StringComparison.Ordinal);

        using AppDbContext context = fixture.Context();
        int batchId = (await context.Batches.SingleAsync()).Id;
        BatchRecipient recipient = await context.BatchRecipients
            .SingleAsync(row => row.BatchId == batchId && row.Cedula == ExecutionPdfFixture.CompleteCedula);

        Assert.Equal(PdfStatus.DESCARTADO, recipient.PdfStatus);
        Assert.Equal(discardedPdf, recipient.PdfPath);
    }

    /// <summary>
    /// §2.28 r9: si la carpeta del mes ya existe en Descartados, el siguiente descarte usa la enumeración que
    /// empieza en <c>(1)</c> y la evidencia de la PLANILLA va en esa misma carpeta enumerada.
    /// </summary>
    [Fact]
    public async Task A_second_discard_in_the_same_month_uses_the_next_enumerated_folder()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports, withIncompleteRetiree: false);

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);
        await fixture.RunAsync();

        string firstCode = fixture.BatchCode;

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);
        await fixture.RunAsync();

        string secondCode = fixture.BatchCode;

        string yearFolder = Path.Combine(
            fixture.OutputFolder,
            DiscardedFolderPolicy.DefaultFolderName,
            ExecutionPdfFixture.PeriodYearFolder);
        string first = Path.Combine(yearFolder, ExecutionPdfFixture.PeriodMonthFolder);
        string second = Path.Combine(yearFolder, ExecutionPdfFixture.PeriodMonthFolder + " (1)");
        string firstName = ExecutionPdfFixture.CompleteFullName + ".pdf";

        Assert.True(File.Exists(Path.Combine(first, firstCode, firstName)));
        Assert.True(File.Exists(Path.Combine(second, secondCode, firstName)));
        Assert.Single(Directory.GetFiles(first, "*.xlsx"));
        Assert.Single(Directory.GetFiles(second, "*.xlsx"));
        Assert.False(Directory.Exists(Path.Combine(yearFolder, ExecutionPdfFixture.PeriodMonthFolder + " (2)")));

        using AppDbContext context = fixture.Context();
        Batch latest = await context.Batches.OrderBy(batch => batch.Id).LastAsync();
        BatchRecipient recipient = await context.BatchRecipients
            .SingleAsync(row => row.BatchId == latest.Id && row.Cedula == ExecutionPdfFixture.CompleteCedula);

        Assert.Equal(PdfStatus.DESCARTADO, recipient.PdfStatus);
        Assert.Equal(Path.Combine(second, secondCode, firstName), recipient.PdfPath);
    }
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
