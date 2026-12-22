using System.IO;
using FonPrebel.Application.Services;
using FonPrebel.Tests.Logging;
using FonPrebel.Tests.Presentation;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// S158 (spec 0.56, §2.12.2 y §3 Fase 5): el informe de notificaciones se escribe en la <b>ruta de informes</b>
/// configurada —<c>&lt;ruta&gt;\AAAA\MES EN LETRAS\DÍA\CÓDIGO DEL LOTE\Informe de notificaciones CÓDIGO.xlsx</c>— y
/// <b>no</b> dentro de la carpeta del lote; si la ruta no está configurada, el informe no se genera y la pantalla lo
/// dice con un motivo claro, sin datos del negocio.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ReportRouteTests
{
    private const string CompleteEmail = "completo@ejemplo.test";
    private const string ReportFileName = "Informe de notificaciones";

    /// <summary>
    /// S158: al terminar el envío, el informe va en la ruta de informes con la estructura del lote y la carpeta del
    /// lote queda sólo con sus PDFs y sin ningún Excel de informe.
    /// </summary>
    [Fact]
    public async Task S158_the_report_goes_to_the_reports_folder_and_not_into_the_batch_folder()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        string code = fixture.BatchCode;
        string reportPath = fixture.ReportPathFor(code);

        Assert.True(File.Exists(reportPath), $"El informe tenía que quedar en la ruta de informes: {reportPath}");
        Assert.StartsWith(fixture.ReportsFolder, reportPath, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith($"Informe de notificaciones {code}.xlsx", reportPath, StringComparison.Ordinal);

        // La carpeta del lote ya no recibe el informe: ni ahí ni en ningún otro lado de la carpeta de salida.
        Assert.False(File.Exists(Path.Combine(fixture.BatchFolder, $"Informe de notificaciones {code}.xlsx")));
        Assert.Empty(Directory.GetFiles(fixture.OutputFolder, $"{ReportFileName}*.xlsx", SearchOption.AllDirectories));

        // La estructura es la del lote —año, mes en letras, día y código—, la misma del día de su creación.
        string dayFolder = Path.GetDirectoryName(Path.GetDirectoryName(reportPath)!)!;
        Assert.Equal(Path.GetFileName(dayFolder), Path.GetFileName(Path.GetDirectoryName(fixture.BatchFolder)!));
    }

    /// <summary>
    /// S163 (spec 0.59, regla 3): sin ruta de reportes configurada el informe <b>se genera igual</b> en la
    /// subcarpeta <c>Reportes</c> de la raíz de salida —la fase 5 ya no se bloquea ni avisa de que falta una
    /// carpeta—, con la misma estructura del lote y sin datos del negocio en el aviso.
    /// </summary>
    [Fact]
    public async Task S163_without_the_reports_folder_the_report_is_generated_in_the_outputs_Reportes_folder()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false, withReportsFolder: false);

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        string code = fixture.BatchCode;

        using FonPrebel.Infrastructure.Database.AppDbContext context = fixture.Context();
        FonPrebel.Domain.Entities.Batch batch = context.Batches.Single(row => row.Code == code);
        string reportsRoot = Path.Combine(fixture.OutputFolder, BatchFolderResolver.ReportsFolderName);
        string reportPath = Path.Combine(
            BatchFolderResolver.ReportBatchFolder(reportsRoot, batch.CreatedAtUtc.ToLocalTime(), code),
            $"Informe de notificaciones {code}.xlsx");

        // El informe existe, en <raíz>\Reportes\AAAA\MES\DÍA\CÓDIGO\, y nunca dentro de la carpeta de los PDFs.
        Assert.True(File.Exists(reportPath), $"El informe tenía que quedar en {reportPath}");
        Assert.False(File.Exists(Path.Combine(fixture.BatchFolder, $"Informe de notificaciones {code}.xlsx")));
        Assert.Empty(Directory.GetFiles(
            Path.Combine(fixture.OutputFolder, "PDFs"),
            $"{ReportFileName}*.xlsx",
            SearchOption.AllDirectories));

        // La pantalla dice que se generó y ya no avisa de que falta una carpeta.
        Assert.True(fixture.Execution.HasReportOutcome, "La pantalla tenía que decir que el informe se generó.");
        Assert.Contains("Informe de notificaciones generado", fixture.Execution.ReportOutcomeText, StringComparison.Ordinal);
        Assert.DoesNotContain("falta", fixture.Execution.ReportOutcomeText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("carpeta de informes", fixture.Execution.ReportOutcomeText, StringComparison.OrdinalIgnoreCase);

        // El aviso también queda en la línea de resultado que la pantalla de Ejecución muestra al terminar.
        Assert.True(fixture.Execution.HasRunResult);
        Assert.Equal(fixture.Execution.ReportOutcomeText, fixture.Execution.RunResultText);
    }
}
