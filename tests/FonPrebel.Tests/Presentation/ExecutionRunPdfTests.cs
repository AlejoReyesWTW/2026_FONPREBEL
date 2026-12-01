using System.IO;
using FonPrebel.Application.Execution;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Infrastructure.Logging;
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

        string path = Path.Combine(fixture.OutputFolder, ExecutionPdfFixture.CompleteCedula + ".pdf");

        Assert.True(File.Exists(path), $"No se generó el PDF del jubilado completo: {path}");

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

        string path = Path.Combine(fixture.OutputFolder, ExecutionPdfFixture.IncompleteCedula + ".pdf");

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

        RunProgress progress = fixture.Execution.RunProgress;

        Assert.Contains(3, progress.OmittedPhases);
        Assert.Equal(5, progress.For(3).OmittedCount);
        Assert.Equal(SubprocessState.Closed, progress.For(3).StateOf(PhaseSubprocess.Phase3GeneratesPdfs));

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

        string[] files = Directory.GetFiles(fixture.OutputFolder, "*.pdf");

        Assert.Single(files);
        Assert.Equal($"{files.Length} de 1 PDFs", fixture.Execution.PdfProgressText);
        Assert.Contains("1 de 1 PDFs", fixture.Execution.PdfPhase.Detail, StringComparison.Ordinal);

        RunProgress progress = fixture.Execution.RunProgress;

        Assert.Equal(
            SubprocessState.Closed,
            progress.For(3).StateOf(PhaseSubprocess.Phase3RecordsRecipients));
    }
}
