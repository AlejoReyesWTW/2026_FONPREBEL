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

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S98 y S103: al confirmar «Cancelar y deshacer» o «Detener aquí» —corrida en curso o lote cargado— los anillos
/// y contadores de fases vuelven a 0. El lote, sus estados y los correos enviados siguen en la base y en el
/// Historial, y nada se borra del disco. El listado de «Envío de correos» ya no existe en la pantalla.
/// </summary>
[Collection(LogCollection.Name)]
public sealed class ExecutionStopCleansEmailListTests
{
    private const string CompleteEmail = "completo@ejemplo.test";
    private const string SecondCedula = "9999999";
    private const string SecondEmail = "segundo@ejemplo.test";

    [Fact]
    public async Task Cancelling_and_undoing_a_loaded_lot_with_the_list_visible_clears_it_and_leaves_the_rings_at_zero()
    {
        using ExecutionPdfFixture fixture = await LoadedLotWithListAsync();

        // S130: al abrir la app un lote LISTO ya no se carga solo; el lote actual de la sesión sí se conserva.
        using ExecutionViewModel reopened = fixture.CreateReopenedScreen();
        await reopened.RefreshCommand.ExecuteAsync(null);
        Assert.False(reopened.HasBatch);

        ExecutionViewModel screen = fixture.Execution;
        await screen.RefreshCommand.ExecuteAsync(null);

        fixture.Dialog.Response = true;
        await screen.CancelCommand.ExecuteAsync(null);

        AssertCancelledAndClean(screen);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();

        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, batch.Status);
        Assert.Equal(2, await context.BatchRecipients.CountAsync(row => row.BatchId == batch.Id));
        Assert.Equal(
            SendStatus.PENDIENTE,
            (await context.BatchRecipients.SingleAsync(row => row.Cedula == ExecutionPdfFixture.CompleteCedula)).SendStatus);

        // S98(4): el PDF se movió a descartados; no se borró ningún archivo del disco.
        string discarded = Path.Combine(
            fixture.DiscardedBatchFolder,
            ExecutionPdfFixture.CompleteFullName + ".pdf");

        Assert.True(File.Exists(discarded), $"El PDF descartado debe seguir en el disco: {discarded}");
    }

    [Fact]
    public async Task Stopping_here_a_loaded_lot_with_the_list_visible_clears_it_and_keeps_the_progress()
    {
        using ExecutionPdfFixture fixture = await LoadedLotWithListAsync();

        // S130: al abrir la app un lote LISTO ya no se carga solo; el lote actual de la sesión sí se conserva.
        using ExecutionViewModel reopened = fixture.CreateReopenedScreen();
        await reopened.RefreshCommand.ExecuteAsync(null);
        Assert.False(reopened.HasBatch);

        ExecutionViewModel screen = fixture.Execution;
        await screen.RefreshCommand.ExecuteAsync(null);

        fixture.Dialog.StopResponse = true;
        await screen.StopHereCommand.ExecuteAsync(null);

        AssertStoppedAndClean(screen);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();

        Assert.Equal(BatchStatus.TERMINADO_POR_ANALISTA, batch.Status);
        Assert.Equal(2, await context.BatchRecipients.CountAsync(row => row.BatchId == batch.Id));

        // «Detener aquí» no toca los archivos: el PDF sigue en la carpeta de salida.
        Assert.True(
            File.Exists(fixture.PdfPathFor(ExecutionPdfFixture.CompleteCedula)),
            "«Detener aquí» no debe borrar ni mover los PDFs.");
    }

    [Fact]
    public async Task Cancelling_the_email_send_with_the_list_visible_clears_it_and_leaves_the_rings_at_zero()
    {
        using ExecutionPdfFixture fixture = await LoadedLotWithListAsync();
        fixture.Dialog.Response = true;

        fixture.EmailBrowser.OnSend = _ => fixture.Execution.CancelCommand.Execute(null);

        bool sent = await fixture.Execution.SendEmailsAsync();

        Assert.False(sent);
        AssertCancelledAndClean(fixture.Execution);

        // S98(3): el lote y sus estados siguen en la base: lo enviado quedó ENVIADO y lo que faltaba PENDIENTE.
        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();

        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, batch.Status);
        Assert.Equal(
            SendStatus.ENVIADO,
            (await context.BatchRecipients.SingleAsync(row => row.Cedula == ExecutionPdfFixture.CompleteCedula)).SendStatus);
        Assert.Equal(
            SendStatus.PENDIENTE,
            (await context.BatchRecipients.SingleAsync(row => row.Cedula == SecondCedula)).SendStatus);

        // S98(4): el PDF se movió a descartados y no se borró del disco.
        string discarded = Path.Combine(
            fixture.DiscardedBatchFolder,
            ExecutionPdfFixture.CompleteFullName + ".pdf");

        Assert.True(File.Exists(discarded), $"El PDF descartado debe seguir en el disco: {discarded}");
    }

    [Fact]
    public async Task Stopping_here_while_sending_with_the_list_visible_clears_it_and_keeps_the_progress()
    {
        using ExecutionPdfFixture fixture = await LoadedLotWithListAsync();
        fixture.Dialog.StopResponse = true;

        fixture.EmailBrowser.OnSend = _ => fixture.Execution.StopHereCommand.Execute(null);

        bool sent = await fixture.Execution.SendEmailsAsync();

        Assert.False(sent);
        AssertStoppedAndClean(fixture.Execution);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();

        Assert.Equal(BatchStatus.TERMINADO_POR_ANALISTA, batch.Status);
        Assert.Equal(
            SendStatus.ENVIADO,
            (await context.BatchRecipients.SingleAsync(row => row.Cedula == ExecutionPdfFixture.CompleteCedula)).SendStatus);
        Assert.Equal(
            SendStatus.PENDIENTE,
            (await context.BatchRecipients.SingleAsync(row => row.Cedula == SecondCedula)).SendStatus);

        // «Detener aquí» no borra ni mueve nada: el PDF sigue donde estaba.
        Assert.True(
            File.Exists(fixture.PdfPathFor(ExecutionPdfFixture.CompleteCedula)),
            "«Detener aquí» no debe borrar ni mover los PDFs.");
    }

    /// <summary>
    /// Deja un lote real con la fase 3 COMPLETADA, correo activo y dos destinatarios con correo para las paradas.
    /// </summary>
    private static async Task<ExecutionPdfFixture> LoadedLotWithListAsync()
    {
        ExecutionPdfFixture fixture = new(withIncompleteRetiree: false);

        await fixture.SetActiveEmailAsync();
        await fixture.RunAsync();
        fixture.SetRecipientEmail(ExecutionPdfFixture.CompleteCedula, CompleteEmail);
        await fixture.AddRecipientAsync(SecondCedula, SecondEmail);

        return fixture;
    }

    /// <summary>
    /// S161 (spec 0.58): «Detener aquí» NO reinicia el tablero: conserva el avance alcanzado con la
    /// fase detenida marcada. Sólo «Cancelar y deshacer» y una corrida nueva lo ponen a cero.
    /// </summary>
    private static void AssertStoppedAndClean(ExecutionViewModel screen)
    {
        RunProgress general = screen.RunProgress;

        Assert.Equal(18, general.ClosedCount);
        Assert.Equal(72, general.Percent);
        Assert.Equal("72", general.PercentText);

        // Las fases 1 a 3 quedaron completas; la 4 (y la 5) siguen en curso o pendientes.
        Assert.All(screen.Phases.Take(3), phase =>
        {
            Assert.Equal(phase.Total, phase.ClosedCount);
            Assert.Equal(100, phase.Progress.Percent);
            Assert.Equal("100", phase.Progress.PercentText);
            Assert.All(phase.Steps, row =>
            {
                Assert.Equal(100, row.Percent);
                Assert.True(row.IsBarFull);
            });
        });

        Assert.All(screen.Phases.Skip(3), phase =>
        {
            Assert.Equal(0, phase.ClosedCount);
            Assert.Equal(0, phase.Progress.Percent);
            Assert.Equal("0", phase.PercentText);
            Assert.All(phase.Steps, row =>
            {
                Assert.Equal(0, row.Percent);
                Assert.False(row.IsBarFull);
                Assert.Equal(PhaseStepState.Pending, row.State);
            });
        });
    }

    /// <summary>
    /// S161 (spec 0.58): «Cancelar y deshacer» **sí** reinicia el tablero a cero, porque descarta lo hecho.
    /// </summary>
    private static void AssertCancelledAndClean(ExecutionViewModel screen)
    {
        RunProgress general = screen.RunProgress;

        Assert.Equal(0, general.ClosedCount);
        Assert.Equal(0, general.Percent);
        Assert.Equal("0", general.PercentText);

        Assert.All(screen.Phases, phase =>
        {
            Assert.Equal(0, phase.ClosedCount);
            Assert.Equal(0, phase.Progress.Percent);
            Assert.Equal("0", phase.PercentText);
            Assert.All(phase.Steps, row =>
            {
                Assert.Equal(0, row.Percent);
                Assert.False(row.IsBarFull);
                Assert.Equal(PhaseStepState.Pending, row.State);
            });
        });
    }
}
