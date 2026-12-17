using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Tests.Logging;
using Microsoft.EntityFrameworkCore;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;
using Xunit;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// T4 y §2.28 reglas 9 a 13: cancelar una corrida no deja rastro usable. La aplicación no borra: mueve los PDFs a
/// la carpeta de descartados, los marca <c>DESCARTADO</c>, guarda la PLANILLA escrita como evidencia y devuelve la
/// PLANILLA a su ruta y con su nombre original desde el respaldo que esa misma corrida verificó.
/// </summary>
/// <remarks>
/// La corrida es la de verdad: libros de Excel reales, el escritor del producto —que crea y verifica su respaldo—
/// y una base SQLite real. Lo que se afirma de la base se lee con un contexto nuevo, no de una propiedad de la
/// pantalla, y lo que se afirma de los archivos se mide con el hash SHA-256 del archivo del analista.
/// </remarks>
[Collection(LogCollection.Name)]
public sealed class CancelRestoresInputsTests
{
    /// <summary>
    /// §2.28 reglas 9 y 10: con la cancelación pedida después de que la fase 2 escribió, la PLANILLA vuelve a su
    /// ruta y con su nombre original, byte a byte, y el respaldo del que se restauró sigue donde estaba.
    /// </summary>
    [Fact]
    public async Task Cancelling_restores_the_planilla_to_its_original_path_byte_for_byte()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports);

        byte[] baseBefore = await File.ReadAllBytesAsync(fixture.BasePath);

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        // El archivo vuelve con su nombre y su contenido, no con el que quedó después de la escritura.
        Assert.True(File.Exists(fixture.PlanillaPath), $"la cancelación dejó la PLANILLA fuera de su ruta: {fixture.PlanillaPath}");
        Assert.Equal(fixture.OriginalPlanillaFileName, Path.GetFileName(fixture.PlanillaPath));
        Assert.Equal(fixture.OriginalPlanillaHash, ExecutionPdfFixture.Hash(fixture.PlanillaPath));

        // El consolidado BASE no se toca nunca: la aplicación sólo abre para escribir la PLANILLA.
        Assert.Equal(baseBefore, await File.ReadAllBytesAsync(fixture.BasePath));

        // El respaldo queda donde estaba: no se renombra ni se mueve (§2.28 regla 9), dentro de Respaldo\año\MM.
        string backupFolder = Path.Combine(
            Path.GetDirectoryName(fixture.PlanillaPath)!,
            "Respaldo",
            ExecutionPdfFixture.PeriodYearFolder,
            ExecutionPdfFixture.PeriodMonthFolder);
        string[] backups = Directory.GetFiles(backupFolder, "*.xlsx");

        Assert.Single(backups);
        Assert.Equal(fixture.OriginalPlanillaHash, ExecutionPdfFixture.Hash(backups[0]));

        // La pantalla dice lo que hizo, sin adornos.
        Assert.Contains("volvió a su ruta", fixture.Execution.RunResultText, StringComparison.Ordinal);
    }

    /// <summary>
    /// §2.28 regla 9: antes de restaurar se guarda la PLANILLA tal como quedó escrita, con fecha y hora, dentro de
    /// la carpeta de descartados del lote. Es la prueba de lo que la corrida hizo sobre el archivo.
    /// </summary>
    [Fact]
    public async Task The_written_planilla_is_kept_as_evidence_before_restoring_it()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports);

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        string batchFolder = Path.Combine(
            fixture.OutputFolder,
            DiscardedFolderPolicy.DefaultFolderName,
            ExecutionPdfFixture.PeriodYearFolder,
            ExecutionPdfFixture.PeriodMonthFolder);
        string[] evidence = Directory.GetFiles(batchFolder);

        // El archivo de evidencia es la PLANILLA escrita, y su nombre dice cuándo se guardó.
        string planilla = Assert.Single(
            evidence,
            path => Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(path).StartsWith("PLANILLA DE COBROS 2026", StringComparison.Ordinal));

        Assert.NotEqual(fixture.OriginalPlanillaFileName, Path.GetFileName(planilla));
        Assert.Matches(@"\d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2}", Path.GetFileName(planilla));

        // Prueba de que la corrida sí escribió: lo que se guardó no es el archivo original.
        Assert.NotEqual(fixture.OriginalPlanillaHash, ExecutionPdfFixture.Hash(planilla));
    }

    /// <summary>
    /// §2.28 regla 9: los PDFs ya generados se mueven a la carpeta de descartados, en año y mes, y dejan de estar
    /// en la carpeta de salida.
    /// </summary>
    [Fact]
    public async Task The_generated_pdfs_end_up_in_the_discarded_folder_and_leave_the_output_folder()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports);

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        string discarded = Path.Combine(
            fixture.OutputFolder,
            DiscardedFolderPolicy.DefaultFolderName,
            ExecutionPdfFixture.PeriodYearFolder,
            ExecutionPdfFixture.PeriodMonthFolder,
            fixture.BatchCode,
            ExecutionPdfFixture.CompleteFullName + ".pdf");

        Assert.True(File.Exists(discarded), $"el PDF del lote no quedó en la carpeta de descartados: {discarded}");

        // La carpeta de salida significa «PDFs de una corrida que terminó»: ya no hay PDFs en la del período.
        Assert.Empty(Directory.GetFiles(fixture.PeriodFolder, "*.pdf", SearchOption.AllDirectories));

        // El archivo se movió, no se reescribió: se sigue abriendo con la cédula del jubilado.
        using PdfDocument pdf = PdfReader.Open(
            new MemoryStream(File.ReadAllBytes(discarded)),
            ExecutionPdfFixture.CompleteCedula,
            PdfDocumentOpenMode.ReadOnly);

        Assert.True(pdf.PageCount >= 1);
    }

    /// <summary>
    /// §2.28 regla 9: cada jubilado con PDF queda marcado <c>DESCARTADO</c> en la base, apuntando a la ruta nueva.
    /// Se lee con un contexto nuevo, así lo que se afirma es lo que quedó guardado y no lo que la corrida recuerda.
    /// </summary>
    [Fact]
    public async Task Each_recipient_reads_discarded_with_its_new_path_in_the_database()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports);

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        string expected = Path.Combine(
            fixture.OutputFolder,
            DiscardedFolderPolicy.DefaultFolderName,
            ExecutionPdfFixture.PeriodYearFolder,
            ExecutionPdfFixture.PeriodMonthFolder,
            fixture.BatchCode,
            ExecutionPdfFixture.CompleteFullName + ".pdf");

        using AppDbContext context = fixture.Context();
        List<BatchRecipient> recipients = await context.BatchRecipients
            .OrderBy(recipient => recipient.Cedula)
            .ToListAsync();

        BatchRecipient generated = recipients.Single(recipient => recipient.Cedula == ExecutionPdfFixture.CompleteCedula);

        Assert.Equal(PdfStatus.DESCARTADO, generated.PdfStatus);
        Assert.Equal(expected, generated.PdfPath);
        Assert.True(File.Exists(generated.PdfPath), $"la base apunta a un archivo que no está: {generated.PdfPath}");

        // El jubilado que no tenía documento no cambia: no había nada suyo que descartar, y sigue sin PDF.
        BatchRecipient withoutDocument = recipients.Single(
            recipient => recipient.Cedula == ExecutionPdfFixture.IncompleteCedula);

        Assert.Equal(PdfStatus.PENDIENTE, withoutDocument.PdfStatus);
        Assert.Null(withoutDocument.PdfPath);
    }

    /// <summary>
    /// §2.28 regla 9: si la corrida no llegó a escribir, no hay nada que restaurar. La pantalla lo dice con esas
    /// palabras y el archivo del analista queda exactamente como estaba.
    /// </summary>
    [Fact]
    public async Task A_run_that_never_wrote_leaves_the_file_untouched_and_says_so()
    {
        using CancelRunFixture fixture = new();

        byte[] before = await File.ReadAllBytesAsync(fixture.PlanillaPath);

        fixture.Dialog.CancelResponse = true;
        fixture.Dialog.WhileConfirmingWrite = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        // La escritura no empezó, así que tampoco hay respaldo ni restauración posible.
        Assert.Equal(0, fixture.Writer.ApplyCalls);
        Assert.Equal(before, await File.ReadAllBytesAsync(fixture.PlanillaPath));
        Assert.Contains("no hay nada que restaurar", fixture.Execution.RunResultText, StringComparison.Ordinal);

        // Sin nada que descartar no se crea la carpeta de descartados: no se inventan archivos vacíos.
        Assert.False(Directory.Exists(Path.Combine(fixture.LocalFolder, DiscardedFolderPolicy.DefaultFolderName)));
    }

    /// <summary>
    /// §2.28 regla 12: la carpeta de descartados se configura en la misma sección de PDFs y, cuando tiene valor, es
    /// la que se usa; vacía cae en la subcarpeta por omisión dentro de la carpeta de salida.
    /// </summary>
    [Fact]
    public async Task A_configured_discarded_folder_is_the_one_that_keeps_the_pdfs()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports);

        string configured = Path.Combine(Path.GetDirectoryName(fixture.OutputFolder)!, "descartados-configurados");

        Directory.CreateDirectory(configured);
        fixture.DiscardedFolder = configured;

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        Assert.True(
            File.Exists(Path.Combine(
                configured,
                ExecutionPdfFixture.PeriodYearFolder,
                ExecutionPdfFixture.PeriodMonthFolder,
                fixture.BatchCode,
                ExecutionPdfFixture.CompleteFullName + ".pdf")),
            "el PDF tiene que quedar en la carpeta de descartados configurada.");

        Assert.False(
            Directory.Exists(Path.Combine(fixture.OutputFolder, DiscardedFolderPolicy.DefaultFolderName)),
            "con carpeta configurada no se usa la subcarpeta por omisión.");
    }

    /// <summary>
    /// §2.30 r14 (T13): al terminar la fase 3 el lote queda abierto esperando el envío de correos, en
    /// <c>LISTO</c>: no se cierra <c>COMPLETADO</c> hasta que la fase 4 termine de enviar lo que correspondía, y
    /// tampoco aparece como corrida interrumpida.
    /// </summary>
    [Fact]
    public async Task A_run_that_finishes_phase_three_leaves_the_batch_open_for_sending()
    {
        using ExecutionPdfFixture fixture = new();

        await fixture.RunAsync();

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();
        BatchExecution execution = await context.BatchExecutions.SingleAsync();

        Assert.Equal(BatchStatus.LISTO, batch.Status);
        Assert.Equal(BatchStatus.LISTO, execution.Status);
        Assert.Null(execution.FinishedAtUtc);

        // El lote abierto sigue siendo el lote activo, pero no es una corrida interrumpida ni reanudable.
        Assert.NotNull(await fixture.State.GetActiveBatchAsync());
        Assert.Null(await fixture.State.FindResumableAsync());
    }

    /// <summary>
    /// §2.28 reglas 4, 9 y 13: un lote descartado no puede enviar nada. No hay correo al que le corresponda salir,
    /// y un PDF <c>DESCARTADO</c> no se regenera ni cuenta como un PDF válido del lote.
    /// </summary>
    [Fact]
    public async Task A_discarded_batch_cannot_send_anything()
    {
        CancelAfterPdfReports reports = new();
        using ExecutionPdfFixture fixture = new(reports: reports);

        reports.AfterFirstBuild = () => fixture.Execution.CancelCommand.Execute(null);

        await fixture.RunAsync();

        int batchId = await BatchIdAsync(fixture);

        // El lote quedó descartado y ninguna de sus personas es "a la que todavía corresponde enviarle".
        using (AppDbContext context = fixture.Context())
        {
            Assert.True(BatchStatusRules.IsDiscarded((await context.Batches.SingleAsync()).Status));
        }

        BatchOperationResult<IReadOnlyList<BatchRecipient>> resendable =
            await fixture.Recipients.ListResendableAsync(batchId);

        Assert.True(resendable.Succeeded);

        // El jubilado cuyo PDF se descartó ya no es "a la que todavía corresponde enviarle": su documento se movió
        // a la carpeta de descartados y no vuelve a usarse.
        Assert.DoesNotContain(
            resendable.Value!,
            recipient => recipient.Cedula == ExecutionPdfFixture.CompleteCedula);

        Assert.All(resendable.Value!, recipient => Assert.NotEqual(PdfStatus.DESCARTADO, recipient.PdfStatus));

        // Y un PDF descartado no se vuelve a generar por ninguna vía: no es un PDF válido del lote.
        RecipientProcessingPolicy policy = new();

        Assert.False(policy.CanRegeneratePdf(PdfStatus.DESCARTADO));
        Assert.False(policy.IsUsablePdf(PdfStatus.DESCARTADO));

        BatchOperationResult<IReadOnlyList<BatchRecipient>> regenerable =
            await fixture.Recipients.ListRegenerablePdfAsync(batchId);

        Assert.True(regenerable.Succeeded);
        Assert.DoesNotContain(regenerable.Value!, recipient => recipient.PdfStatus == PdfStatus.DESCARTADO);
    }

    private static async Task<int> BatchIdAsync(ExecutionPdfFixture fixture)
    {
        using AppDbContext context = fixture.Context();

        return (await context.Batches.SingleAsync()).Id;
    }
}
