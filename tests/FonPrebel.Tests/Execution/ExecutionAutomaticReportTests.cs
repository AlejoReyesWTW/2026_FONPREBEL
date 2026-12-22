using System.IO;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Logging;
using FonPrebel.Tests.Outlook;
using FonPrebel.Tests.Presentation;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Execution;

/// <summary>
/// S145 (spec 0.52, T92): al terminar el envío de correos la Fase 5 arranca sola. Primero se hace el segundo
/// intento automático de los destinatarios FALLIDO o INCIERTO y después se genera el informe, haya fallos o no, sin
/// que el analista pulse nada. Lo que no se pudo enviar tras el segundo intento queda dicho —«no se pudo enviar
/// después del segundo intento»— en la bitácora y en la hoja «No notificados», y la bitácora nunca escribe una
/// dirección de correo. Al volver a Ejecución el estado del lote recién terminado sigue a la vista.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionAutomaticReportTests
{
    private const string CompleteEmail = "completo@ejemplo.test";
    private const string FailedEmail = "no.salio@ejemplo.test";
    private const string FailedCedula = "2000001";
    private const string UncertainEmail = "quiza.salio@ejemplo.test";
    private const string UncertainCedula = "2000004";
    private const string NotSentPhrase = "no se pudo enviar después del segundo intento";

    /// <summary>
    /// S145(1) y (5): tras el envío, el informe existe sin una segunda pulsación, la fase 5 queda COMPLETADA en la
    /// base y el lote COMPLETADO, y el play no ofrece «Generar informe de notificaciones»: ofrece la ejecución nueva.
    /// </summary>
    [Fact]
    public async Task S145_the_report_is_generated_right_after_the_send_without_a_second_click()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        string reportPath = Path.Combine(fixture.BatchFolder, $"Informe de notificaciones {fixture.BatchCode}.xlsx");

        Assert.Equal(1, fixture.EmailBrowser.SendCalls);
        Assert.True(File.Exists(reportPath), $"El informe debía quedar escrito en {reportPath}.");
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReportPhase.StateLabel);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();
        PhaseExecution phase5 = await context.PhaseExecutions
            .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 5);

        Assert.Equal(BatchStatus.COMPLETADO, batch.Status);
        Assert.Equal(PhaseStatus.COMPLETADA, phase5.Status);
        Assert.NotNull(phase5.FinishedAtUtc);

        // S131: la corrida terminó, los anillos vuelven a 0 y el play ofrece la ejecución nueva.
        Assert.Equal(0, fixture.Execution.RunProgress.ClosedCount);
        Assert.All(fixture.Execution.Phases, phase => Assert.Equal(0, phase.ClosedCount));
        Assert.True(fixture.Execution.IsNewRunOffered);
        Assert.Equal(ExecutionNotices.NewRunActionLegend, fixture.Execution.PlayLegend);
        Assert.NotEqual("Generar informe de notificaciones", fixture.Execution.PlayLegend);
    }

    /// <summary>
    /// S145(1) y (2): el destinatario FALLIDO entra al segundo intento automático —sin pulsar nada—, vuelve a
    /// fallar y queda dicho en la bitácora con su motivo, sin la dirección de correo; el informe lo lista en «No
    /// notificados» con la frase del segundo intento y el otro destinatario queda en «Notificados».
    /// </summary>
    [Fact]
    public async Task S145_a_recipient_that_fails_again_is_reported_after_the_second_attempt_without_its_address()
    {
        using ExecutionPdfFixture fixture = await FixtureWithFailedRecipientAsync();

        // Un solo clic: envío, segundo intento automático del FALLIDO e informe.
        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        Assert.Equal(3, fixture.EmailBrowser.SendCalls);
        Assert.Equal(2, fixture.EmailBrowser.SentMessages.Count(message => message.To == FailedEmail));

        BatchRecipient failed = await fixture.ReadRecipientAsync(FailedCedula);

        Assert.Equal(SendStatus.FALLIDO, failed.SendStatus);
        Assert.Equal(2, failed.SendAttemptCount);
        Assert.Contains("Outlook rechazó al destinatario", failed.LastErrorMessage!, StringComparison.Ordinal);
        Assert.Equal(
            SendStatus.ENVIADO,
            (await fixture.ReadRecipientAsync(ExecutionPdfFixture.CompleteCedula)).SendStatus);

        string log = LogText(fixture);

        Assert.Contains(NotSentPhrase, log, StringComparison.Ordinal);
        Assert.Contains(FailedCedula, log, StringComparison.Ordinal);
        Assert.Contains("Outlook rechazó al destinatario", log, StringComparison.Ordinal);
        Assert.DoesNotContain(FailedEmail, log, StringComparison.Ordinal);
        Assert.DoesNotContain(CompleteEmail, log, StringComparison.Ordinal);

        string reportPath = Path.Combine(fixture.BatchFolder, $"Informe de notificaciones {fixture.BatchCode}.xlsx");

        Assert.True(File.Exists(reportPath), $"El informe debía quedar escrito en {reportPath}.");

        IReadOnlyList<string> notNotified = RowOf(ReadSheet(reportPath, "No notificados"), FailedCedula);

        Assert.Equal("Fallido", notNotified[3]);
        Assert.Contains(NotSentPhrase, notNotified[4], StringComparison.Ordinal);
        Assert.Contains("Outlook rechazó al destinatario", notNotified[4], StringComparison.Ordinal);
        Assert.Contains(
            ReadSheet(reportPath, "Notificados"),
            row => row.Count > 0 && row[0] == ExecutionPdfFixture.CompleteCedula);
    }

    /// <summary>
    /// S145(1): el destinatario INCIERTO también entra al segundo intento automático —puede que ya hubiera salido y
    /// el analista acepta el riesgo de duplicar—; si sale, queda ENVIADO y su fila pasa a «Notificados».
    /// </summary>
    [Fact]
    public async Task S145_an_uncertain_recipient_also_enters_the_automatic_second_attempt()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.AddRecipientAsync(UncertainCedula, UncertainEmail);

        int batchId;

        using (AppDbContext context = fixture.Context())
        {
            batchId = (await context.Batches.SingleAsync()).Id;
        }

        BatchOperationResult uncertain = await fixture.Recipients.UpdateSendStatusAsync(
            new RecipientSendUpdate(batchId, UncertainCedula, SendStatus.INCIERTO, ErrorMessage: "quedó a medias."));

        Assert.True(uncertain.Succeeded, uncertain.Detail);

        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        // Primera tanda (el completo) más el segundo intento del INCIERTO: los dos salieron.
        Assert.Equal(2, fixture.EmailBrowser.SendCalls);
        Assert.Equal(
            SendStatus.ENVIADO,
            (await fixture.ReadRecipientAsync(UncertainCedula)).SendStatus);

        string reportPath = Path.Combine(fixture.BatchFolder, $"Informe de notificaciones {fixture.BatchCode}.xlsx");

        Assert.True(File.Exists(reportPath), $"El informe debía quedar escrito en {reportPath}.");
        Assert.Contains(
            ReadSheet(reportPath, "Notificados"),
            row => row.Count > 0 && row[0] == UncertainCedula);
    }

    /// <summary>
    /// S145(3) y (5): al volver a Ejecución —un refresco de la pantalla, como al navegar a otra sección y regresar—
    /// el lote recién terminado sigue a la vista con su estado, la fase 5 sigue COMPLETADA en la base, el informe
    /// sigue disponible y los anillos siguen en 0 con el play ofreciendo la ejecución nueva.
    /// </summary>
    [Fact]
    public async Task S145_coming_back_to_execution_keeps_the_finished_lot_and_its_report_coherent()
    {
        using ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);
        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        string code = fixture.BatchCode;

        // Navegar a otra sección y volver: la vista se desactiva y se activa, que es un refresco completo.
        fixture.Execution.Deactivate();
        fixture.Execution.Activate();
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.HasBatch);
        Assert.Equal(code, fixture.Execution.BatchCode);
        Assert.Equal(ExecutionLabels.BatchStatusLabel(BatchStatus.COMPLETADO), fixture.Execution.BatchStatusText);
        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.ReportPhase.StateLabel);
        Assert.True(fixture.Execution.HasReportOutcome);
        Assert.Contains("Informe de notificaciones", fixture.Execution.ReportOutcomeText, StringComparison.Ordinal);

        // Los anillos siguen en 0 de forma uniforme y el play ofrece la ejecución nueva.
        Assert.Equal(0, fixture.Execution.RunProgress.ClosedCount);
        Assert.All(fixture.Execution.Phases, phase => Assert.Equal(0, phase.ClosedCount));
        Assert.True(fixture.Execution.IsNewRunOffered);
        Assert.Equal(ExecutionNotices.NewRunActionLegend, fixture.Execution.PlayLegend);
        Assert.True(fixture.Execution.PrimaryActionIsEnabled);

        // El lote y su informe siguen enteros en la base y en la carpeta del lote.
        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();

        Assert.Equal(code, batch.Code);
        Assert.Equal(BatchStatus.COMPLETADO, batch.Status);

        string reportPath = Path.Combine(fixture.BatchFolder, $"Informe de notificaciones {code}.xlsx");

        Assert.True(File.Exists(reportPath), $"El informe debía seguir en {reportPath}.");
    }

    /// <summary>
    /// S145(2): la bitácora nunca escribe la dirección de correo del destinatario, tampoco cuando el envío falla:
    /// el destinatario se nombra por su cédula y el motivo es el del fallo.
    /// </summary>
    [Fact]
    public async Task S145_the_log_never_writes_the_recipient_address()
    {
        using ExecutionPdfFixture fixture = await FixtureWithFailedRecipientAsync();

        await fixture.Execution.PrimaryActionCommand.ExecuteAsync(null);

        string execution = LogText(fixture);
        string errors = string.Join(
            '\n',
            LogFileReader.ReadLastLines(fixture.Paths.ErrorLogPath(DateOnly.FromDateTime(DateTime.Now)), 500));

        foreach (string email in new[] { CompleteEmail, FailedEmail })
        {
            Assert.DoesNotContain(email, execution, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(email, errors, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains(FailedCedula, execution, StringComparison.Ordinal);
    }

    /// <summary>Corrida con un destinatario que sale y otro que falla siempre, con el envío ya preparado.</summary>
    private static async Task<ExecutionPdfFixture> FixtureWithFailedRecipientAsync()
    {
        ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.AddRecipientAsync(FailedCedula, FailedEmail);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        fixture.EmailBrowser.SendHandler = message =>
            message.To == FailedEmail
                ? OutlookSendResult.Failed("Outlook rechazó al destinatario")
                : OutlookSendResult.Sent;

        return fixture;
    }

    private static string LogText(ExecutionPdfFixture fixture) =>
        string.Join(
            '\n',
            LogFileReader.ReadLastLines(fixture.Paths.ExecutionLogPath(DateOnly.FromDateTime(DateTime.Now)), 500));

    private static IReadOnlyList<string> RowOf(IReadOnlyList<IReadOnlyList<string>> rows, string cedula) =>
        Assert.Single(rows, row => row.Count > 0 && row[0] == cedula);

    private static IReadOnlyList<IReadOnlyList<string>> ReadSheet(string path, string sheetName)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Open(path, false);
        WorkbookPart workbook = document.WorkbookPart!;
        Sheet sheet = workbook.Workbook.Sheets!.Elements<Sheet>().Single(item => item.Name!.Value == sheetName);
        WorksheetPart part = (WorksheetPart)workbook.GetPartById(sheet.Id!.Value!);

        return [.. part.Worksheet.Descendants<Row>()
            .OrderBy(row => row.RowIndex?.Value ?? 0)
            .Select(row => (IReadOnlyList<string>)[.. row.Elements<Cell>()
                .OrderBy(cell => cell.CellReference?.Value, StringComparer.Ordinal)
                .Select(TextOf)])];
    }

    private static string TextOf(Cell cell) =>
        cell.InlineString is { } inline ? inline.InnerText : cell.CellValue?.Text ?? string.Empty;
}
