using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels.Execution;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// T4 y §2.28 regla 9 sobre la corrida que se interrumpió sin ningún proceso que la estuviera haciendo (Anexo F.10):
/// cancelar significa lo mismo que en una corrida viva. La aplicación no borra: mueve los PDFs que quedaron en la
/// carpeta de salida a la carpeta de descartados y devuelve la PLANILLA del analista a su ruta y con su nombre
/// original desde el respaldo que esa misma corrida verificó.
/// </summary>
/// <remarks>
/// Es el escenario que reportó el analista —corrió con una ruta equivocada, el proceso murió y no pudo volver a
/// intentarlo—, armado con los mismos servicios que usa la aplicación sobre una base SQLite real: el lote queda en
/// <c>EJECUTANDO</c> con las fases 1 y 2 completadas, el respaldo registrado en su ejecución y un PDF en la carpeta de
/// salida. Vive en su propio archivo porque <see cref="StaleExecutionTests"/> está en el límite de 400 líneas (S2).
/// </remarks>
public sealed class InterruptedCancelRestoreTests
{
    /// <summary>
    /// §2.28 reglas 9 y 10: cancelar la corrida interrumpida devuelve la PLANILLA byte a byte a su ruta, mueve el PDF
    /// a la carpeta del año y el mes dentro de los descartados y deja a su jubilado en <c>DESCARTADO</c> con la ruta
    /// nueva, leída de la base con un contexto nuevo.
    /// </summary>
    [Fact]
    public async Task Cancelling_an_interrupted_run_returns_the_planilla_and_discards_its_pdfs()
    {
        using StaleExecutionFixture fixture = new();
        StuckRun run = await fixture.SeedInterruptedRunWithWrittenPlanillaAsync();
        fixture.Gate.Report(true);
        await fixture.Execution.RefreshCommand.ExecuteAsync(null);

        fixture.Dialog.InterruptedResponse = true;

        await fixture.Execution.CancelInterruptedCommand.ExecuteAsync(null);

        // La PLANILLA vuelve a su ruta y con su nombre original, con el contenido del respaldo.
        Assert.True(File.Exists(fixture.PlanillaPath));
        Assert.Equal(fixture.OriginalPlanillaBytes, await File.ReadAllBytesAsync(fixture.PlanillaPath));

        // El respaldo se queda donde estaba: no se renombra ni se mueve.
        Assert.Equal(fixture.OriginalPlanillaBytes, await File.ReadAllBytesAsync(fixture.BackupPath));

        // S143: el PDF sale de la carpeta de salida y aparece en la carpeta del lote dentro de los descartados,
        // <Descartados>\AAAA\MES\DÍA\CÓDIGO, con la fecha de creación del lote.
        BatchStateSnapshot snapshot = (await fixture.State.GetBatchAsync(run.BatchId))!;
        string discarded = Path.Combine(
            fixture.DiscardedBatchFolder(run.Code, snapshot.CreatedAtUtc),
            "JUBILADO CON PDF.pdf");

        Assert.True(File.Exists(discarded), $"el PDF no quedó en la carpeta de descartados: {discarded}");
        Assert.False(File.Exists(fixture.PdfPath), "el PDF no puede seguir en la carpeta de salida.");
        Assert.Equal(StaleExecutionFixture.PdfBytes, await File.ReadAllBytesAsync(discarded));

        // La base lo dice con un contexto nuevo: DESCARTADO y la ruta nueva.
        using AppDbContext context = fixture.Context();
        BatchRecipient recipient = await context.BatchRecipients.SingleAsync();

        Assert.Equal(PdfStatus.DESCARTADO, recipient.PdfStatus);
        Assert.Equal(discarded, recipient.PdfPath);
        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, (await context.Batches.SingleAsync()).Status);

        // Y la pantalla lo cuenta, sin adornos.
        Assert.Contains("volvió a su ruta", fixture.Execution.NoticeText, StringComparison.Ordinal);
    }
}
