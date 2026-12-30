using System.IO;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels.History;
using FonPrebel.Tests.Presentation;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// S156: el periodo del lote sale de la pestaña de la PLANILLA (el Consolidado 2) y no del reloj; el informe de
/// la Fase 5 dice con etiquetas inequívocas de qué mes son los datos y cuándo se ejecutó.
/// </summary>
[Collection(FonPrebel.Tests.Logging.LogCollection.Name)]
public sealed class BatchPeriodAndReportLabelsTests
{
    private const string CompleteEmail = "completo@ejemplo.test";

    /// <summary>
    /// S156 r1: con la pestaña «AGOSTO 2025» en la PLANILLA, el lote queda con el periodo de la hoja —agosto de
    /// 2025— y no con el mes del reloj.
    /// </summary>
    [Fact]
    public async Task The_batch_period_comes_from_the_planilla_sheet_not_from_the_clock()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false, planillaSheet: "AGOSTO 2025");

        await fixture.RunAsync();

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.OrderBy(item => item.Id).LastAsync();

        Assert.Equal(2025, batch.PeriodYear);
        Assert.Equal(8, batch.PeriodMonth);

        // S156 r3: la fila del Historial muestra ese mismo periodo como el mes de los datos.
        HistoryBatchRow row = new(new BatchHistoryEntry(
            batch.Id,
            batch.Code,
            batch.CreatedAtUtc,
            batch.Status,
            batch.PeriodYear,
            batch.PeriodMonth,
            0,
            0,
            new BatchEmailCounts(0, 0, 0, 0, 0),
            []));

        Assert.Equal("Agosto de 2025", row.PeriodText);
    }

    /// <summary>
    /// S156 r1: dos formatos del mismo mes («noviembre» en la BASE y «NOVIEMBRE 2026» en la PLANILLA) no se
    /// bloquean y el lote toma ese mes y ese año.
    /// </summary>
    [Fact]
    public async Task The_same_month_in_two_formats_sets_the_batch_period_to_that_month()
    {
        using S155ReloadFixture fixture = new();
        fixture.Store[AppConfigurationKeys.ConsolidatedSheet] = "noviembre";
        fixture.Store[AppConfigurationKeys.PlanillaSheet] = "NOVIEMBRE 2026";

        await fixture.RunAsync();

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();

        Assert.Equal(2026, batch.PeriodYear);
        Assert.Equal(11, batch.PeriodMonth);
    }

    /// <summary>
    /// S156 r2: el informe de la Fase 5 dice «Datos de: agosto de 2025» y «Ejecutado el: …» con la fecha y hora en
    /// que corrió, no con el mes del reloj.
    /// </summary>
    [Fact]
    public async Task The_phase_five_report_labels_the_data_month_and_the_execution_time()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false, planillaSheet: "AGOSTO 2025");
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        string reportPath = fixture.ReportPath;

        Assert.True(File.Exists(reportPath), $"El informe debía quedar escrito en {reportPath}.");

        foreach (string sheetName in new[] { "Notificados", "No notificados" })
        {
            string identification = IdentificationOf(reportPath, sheetName);

            Assert.Contains("Datos de: agosto de 2025", identification, StringComparison.Ordinal);
            Assert.Matches(new Regex(@"Ejecutado el: \d{2}/\d{2}/\d{4} \d{2}:\d{2}"), identification);
            Assert.Matches(new Regex(@"Duración: \d{2}:\d{2}:\d{2}"), identification);
            Assert.DoesNotContain("Período:", identification, StringComparison.Ordinal);
            Assert.DoesNotContain("Generado:", identification, StringComparison.Ordinal);
        }
    }

    private static string IdentificationOf(string path, string sheetName)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);
        WorkbookPart workbook = document.WorkbookPart!;
        Sheet sheet = workbook.Workbook.Sheets!.Elements<Sheet>().Single(item => item.Name!.Value == sheetName);
        WorksheetPart part = (WorksheetPart)workbook.GetPartById(sheet.Id!.Value!);
        List<string> rows = [];

        foreach (Row row in part.Worksheet.Descendants<Row>().OrderBy(item => item.RowIndex?.Value ?? 0))
        {
            string first = TextOf(row.Elements<Cell>().FirstOrDefault());

            if (first == "CÉDULA")
            {
                break;
            }

            rows.Add(first);
        }

        return string.Join(" | ", rows);
    }

    private static string TextOf(Cell? cell)
    {
        if (cell is null)
        {
            return string.Empty;
        }

        return cell.InlineString is { } inline ? inline.InnerText : cell.CellValue?.Text ?? string.Empty;
    }
}
