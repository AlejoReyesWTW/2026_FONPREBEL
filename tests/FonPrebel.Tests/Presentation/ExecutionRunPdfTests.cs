using System.IO;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Infrastructure.Pdf;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Logging;
using Microsoft.EntityFrameworkCore;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;
using Xunit;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// T1 y S12 (§3, «Fase 3: Generación de PDFs»): la corrida genera un PDF por jubilado con la planilla que la
/// fase 2 acaba de escribir, lo cifra con la cédula sin puntos, deja el resultado de cada jubilado en SQLite y
/// no genera documento para quien tiene una fila sin completar. Sin carpeta de salida la fase se omite y el
/// proceso termina bien después de la fase 2 (§2.24.1).
/// </summary>
/// <remarks>
/// Los libros son reales y los escribe la corrida con su calculadora y su escritor, así el PDF sale de lo que
/// quedó en el archivo y no de lo que la prueba supuso. La bitácora se redirige a una carpeta temporal, por eso
/// la colección sin paralelismo.
/// </remarks>
[Collection(LogCollection.Name)]
public sealed class ExecutionRunPdfTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    /// <summary>
    /// §3 y §2.11: el jubilado con todas sus filas completas recibe su archivo y el archivo se abre con su
    /// cédula sin puntos. El resultado queda registrado en el lote con su estado y su ruta.
    /// </summary>
    [Fact]
    public async Task A_complete_retiree_gets_a_pdf_that_reopens_with_the_cedula()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.RunAsync();

        string path = fixture.PdfPathFor(ExecutionPdfFixture.CompleteCedula);

        Assert.True(File.Exists(path), $"No se generó el PDF del jubilado completo: {path}");
        Assert.Equal(ExecutionPdfFixture.CompleteFullName + ".pdf", Path.GetFileName(path));
        Assert.Equal(fixture.BatchCode, Path.GetFileName(Path.GetDirectoryName(path)!));

        using PdfDocument pdf = PdfReader.Open(
            new MemoryStream(File.ReadAllBytes(path)),
            ExecutionPdfFixture.CompleteCedula,
            PdfDocumentOpenMode.ReadOnly);

        Assert.True(pdf.PageCount >= 1);

        using AppDbContext context = fixture.Context();
        BatchRecipient recipient = await context.BatchRecipients
            .SingleAsync(row => row.Cedula == ExecutionPdfFixture.CompleteCedula);

        Assert.Equal(PdfStatus.GENERADO, recipient.PdfStatus);
        Assert.Equal(path, recipient.PdfPath);
        Assert.Null(recipient.LastErrorMessage);
    }

    /// <summary>
    /// §3: el jubilado con una fila sin completar no recibe documento, el motivo queda en la bitácora de
    /// incongruencias y su estado en el lote es el de una generación fallida, no el de una pendiente.
    /// </summary>
    [Fact]
    public async Task A_retiree_with_a_missing_value_gets_no_file_and_a_recorded_reason()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.RunAsync();

        string path = fixture.PdfPathFor(ExecutionPdfFixture.IncompleteCedula);

        Assert.False(File.Exists(path), $"Se generó un documento para un jubilado con datos incompletos: {path}");

        using AppDbContext context = fixture.Context();
        BatchRecipient recipient = await context.BatchRecipients
            .SingleAsync(row => row.Cedula == ExecutionPdfFixture.IncompleteCedula);

        Assert.Equal(PdfStatus.FALLIDO, recipient.PdfStatus);
        Assert.Null(recipient.PdfPath);
        Assert.Contains("CUOTA MENSUAL", recipient.LastErrorMessage!, StringComparison.Ordinal);

        // El motivo queda en la bitácora que se revisa para decidir qué corregir (S57).
        string[] inconsistencies = [.. LogFileReader.ReadLastLines(fixture.Paths.InconsistencyLogPath(Today), 50)];
        string line = Assert.Single(inconsistencies, text => text.Contains("sin PDF", StringComparison.Ordinal));

        Assert.Contains(ExecutionPdfFixture.IncompleteCedula, line, StringComparison.Ordinal);
        Assert.Contains("CUOTA MENSUAL", line, StringComparison.Ordinal);

        // Y el resultado de la corrida informa cuántos quedaron sin generar (§3).
        Assert.Contains("1 jubilado", fixture.Execution.PdfOutcomeText, StringComparison.Ordinal);
    }

    /// <summary>
    /// §2.24.1: sin carpeta de salida configurada la fase 3 se omite, el indicador la marca como omitida, la
    /// fase queda registrada como cancelada con su motivo y el proceso termina bien después de la fase 2.
    /// </summary>
    [Fact]
    public async Task With_no_output_folder_the_phase_is_omitted_and_the_run_still_succeeds()
    {
        using ExecutionPdfFixture fixture = new(withOutputFolder: false);

        await fixture.RunAsync();

        Assert.False(Directory.Exists(fixture.OutputFolder));

        Assert.Equal(RunPhaseItem.DoneState, fixture.Execution.CompletePhase.StateLabel);
        Assert.Contains("quedó completa", fixture.Execution.RunResultText, StringComparison.Ordinal);
        Assert.Contains("omitida", fixture.Execution.PdfOutcomeText, StringComparison.Ordinal);
        Assert.Equal(RunPhaseItem.OmittedState, fixture.Execution.PdfPhase.StateLabel);

        // S91: la fase omitida queda reflejada en su estado visible y en la base, y el avance logrado se conserva.
        Assert.Equal(18, fixture.Execution.RunProgress.ClosedCount);
        Assert.Equal(5, fixture.Execution.RunProgress.For(3).ClosedCount);
        Assert.Equal(5, fixture.Execution.RunProgress.For(3).OmittedCount);

        using AppDbContext context = fixture.Context();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();
        PhaseExecution phase = await context.PhaseExecutions
            .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 3);

        Assert.Equal(PhaseStatus.CANCELADA, phase.Status);
        Assert.Equal("OMITIDA", phase.LastErrorCode);
        Assert.Contains("carpeta de salida", phase.LastErrorMessage!, StringComparison.Ordinal);

        // Sin carpeta no se genera nada ni se registra a nadie: la fase no empezó.
        Assert.Empty(await context.BatchRecipients.ToListAsync());
    }

    /// <summary>
    /// §3, punto 5: el avance de la fase son los PDFs generados sobre el total, y cuenta lo que de verdad
    /// quedó en la carpeta.
    /// </summary>
    [Fact]
    public async Task The_progress_counts_match_the_pdfs_written()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.RunAsync();

        string[] files = Directory.GetFiles(fixture.PeriodFolder, "*.pdf", SearchOption.AllDirectories);

        Assert.Single(files);
        Assert.Equal($"{files.Length} de 1 PDFs", fixture.Execution.PdfProgressText);
        Assert.Contains("1 de 1 PDFs", fixture.Execution.PdfPhase.Detail, StringComparison.Ordinal);

        // S91: el conteo real del lote queda en la base y en la pantalla en su línea de resultado; el anillo
        // conserva el avance logrado al terminar la corrida.
        using AppDbContext after = fixture.Context();
        BatchRecipient recipient = await after.BatchRecipients
            .SingleAsync(row => row.Cedula == ExecutionPdfFixture.CompleteCedula);

        Assert.Equal(PdfStatus.GENERADO, recipient.PdfStatus);
        Assert.Equal(5, fixture.Execution.RunProgress.For(3).ClosedCount);
        Assert.Equal(18, fixture.Execution.RunProgress.ClosedCount);
    }

    /// <summary>
    /// §2.27 reglas 5 y 7 con §2.28 regla 9: la cancelación pedida mientras se generaba el primer PDF se atiende al
    /// terminar ese paso, nunca dentro del archivo. La aplicación **no borra: mueve y restaura** —el PDF ya generado
    /// queda en la carpeta de descartados del lote y deja de estar en la de salida, y la PLANILLA vuelve a su ruta—,
    /// la fase queda cerrada como cancelada con su motivo y el lote en <c>CANCELADO_POR_ANALISTA</c>, que no vuelve a
    /// ejecutarse y por eso no envía correos.
    /// </summary>
    [Fact]
    public async Task Cancelling_between_the_pdfs_moves_the_generated_files_and_discards_the_batch()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports);

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        string batchCode;

        using (AppDbContext reading = fixture.Context())
        {
            batchCode = (await reading.Batches.SingleAsync()).Code;
        }

        // Regla 9: el archivo generado se movió al lote dentro de la carpeta de descartados y se abre con la cédula.
        string path = Path.Combine(
            fixture.OutputFolder,
            DiscardedFolderPolicy.DefaultFolderName,
            ExecutionPdfFixture.PeriodYearFolder,
            ExecutionPdfFixture.PeriodMonthFolder,
            batchCode,
            ExecutionPdfFixture.CompleteFullName + ".pdf");

        Assert.True(File.Exists(path), $"La cancelación no dejó el PDF en la carpeta de descartados: {path}");
        Assert.Empty(Directory.GetFiles(fixture.PeriodFolder, "*.pdf", SearchOption.AllDirectories));

        using (PdfDocument pdf = PdfReader.Open(
            new MemoryStream(File.ReadAllBytes(path)),
            ExecutionPdfFixture.CompleteCedula,
            PdfDocumentOpenMode.ReadOnly))
        {
            Assert.True(pdf.PageCount >= 1);
        }

        // La PLANILLA vuelve a su ruta y con su nombre original, no queda la versión a medio escribir.
        Assert.True(File.Exists(fixture.PlanillaPath), "la cancelación no devolvió la PLANILLA a su ruta.");
        Assert.Equal(fixture.OriginalPlanillaHash, ExecutionPdfFixture.Hash(fixture.PlanillaPath));

        // El modal que se mostró fue el de la cancelación, y la explicación nombra lo que de verdad pasa.
        Assert.Equal(ExecutionNotices.CancelConfirmationTitle, fixture.Dialog.LastTitle);
        Assert.Contains("no se tendrán en cuenta para el envío de correos", fixture.Dialog.LastMessage, StringComparison.Ordinal);
        Assert.Contains("se descarta", fixture.Dialog.LastMessage, StringComparison.Ordinal);

        // Regla 7: el botón de cancelar desapareció y el play queda disponible para una ejecución nueva.
        Assert.False(fixture.Execution.ShowsCancelAction);
        Assert.True(fixture.Execution.CanStart);
        Assert.Equal(ExecutionViewModel.PrimaryActionState.Ready, fixture.Execution.ActionState);
        Assert.Equal(RunPhaseItem.CancelledState, fixture.Execution.PdfPhase.StateLabel);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();

        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, batch.Status);
        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, execution.Status);

        PhaseExecution phase = await context.PhaseExecutions
            .SingleAsync(row => row.BatchExecutionId == execution.Id && row.Phase == 3);

        Assert.Equal(PhaseStatus.CANCELADA, phase.Status);
        Assert.Equal("CANCELADO_POR_ANALISTA", phase.LastErrorCode);
        Assert.Equal(1, phase.ProcessedCount);
        Assert.Equal(1, phase.TotalCount);
    }
}

/// <summary>
/// Generador de PDFs que deja correr el del producto y, después de generar el primer archivo, dispara lo que la
/// prueba pida. El PDF sale de verdad: lo único que agrega es el punto de observación dentro de la fase 3.
/// </summary>
internal sealed class CancelAfterPdfReports : IPdfReportBuilder
{
    private readonly PdfReportBuilder _inner = new();

    internal Action? AfterFirstBuild { get; set; }

    public byte[] Build(PdfReportDocument document)
    {
        byte[] bytes = _inner.Build(document);

        Action? hook = AfterFirstBuild;
        AfterFirstBuild = null;
        hook?.Invoke();

        return bytes;
    }
}
