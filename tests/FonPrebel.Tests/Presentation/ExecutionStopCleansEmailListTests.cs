using System.IO;
using System.Windows;
using System.Windows.Controls;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Entities;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views.Shared;
using FonPrebel.Tests.Logging;
using Microsoft.EntityFrameworkCore;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S98: al confirmar «Cancelar y deshacer» o «Detener aquí» con el listado de «Envío de correos» visible —corrida
/// en curso o lote cargado— la colección de destinatarios y sus contadores quedan vacíos y los anillos vuelven a 0.
/// El lote, sus estados y los correos enviados siguen en la base y en el Historial, y nada se borra del disco.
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
        using ExecutionViewModel screen = fixture.CreateReopenedScreen();
        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.NotEmpty(screen.EmailProgressRows);
        Assert.True(screen.HasEmailRoster);
        Assert.NotEmpty(screen.EmailCounterText);

        fixture.Dialog.Response = true;
        await screen.CancelCommand.ExecuteAsync(null);

        AssertStoppedAndClean(screen);

        using AppDbContext context = fixture.Context();
        Batch batch = await context.Batches.SingleAsync();

        Assert.Equal(BatchStatus.CANCELADO_POR_ANALISTA, batch.Status);
        Assert.Equal(2, await context.BatchRecipients.CountAsync(row => row.BatchId == batch.Id));
        Assert.Equal(
            SendStatus.PENDIENTE,
            (await context.BatchRecipients.SingleAsync(row => row.Cedula == ExecutionPdfFixture.CompleteCedula)).SendStatus);

        // S98(4): el PDF se movió a descartados; no se borró ningún archivo del disco.
        string discarded = Path.Combine(
            fixture.OutputFolder,
            DiscardedFolderPolicy.DefaultFolderName,
            ExecutionPdfFixture.PeriodYearFolder,
            ExecutionPdfFixture.PeriodMonthFolder,
            ExecutionPdfFixture.CompleteCedula + ".pdf");

        Assert.True(File.Exists(discarded), $"El PDF descartado debe seguir en el disco: {discarded}");
    }

    [Fact]
    public async Task Stopping_here_a_loaded_lot_with_the_list_visible_clears_it_and_leaves_the_rings_at_zero()
    {
        using ExecutionPdfFixture fixture = await LoadedLotWithListAsync();
        using ExecutionViewModel screen = fixture.CreateReopenedScreen();
        await screen.RefreshCommand.ExecuteAsync(null);

        Assert.NotEmpty(screen.EmailProgressRows);
        Assert.True(screen.HasEmailRoster);
        Assert.NotEmpty(screen.EmailCounterText);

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

        bool rosterVisibleWhileSending = false;
        fixture.EmailBrowser.OnSend = _ =>
        {
            rosterVisibleWhileSending =
                fixture.Execution.HasEmailRoster && fixture.Execution.EmailProgressRows.Count > 0;
            fixture.Execution.CancelCommand.Execute(null);
        };

        bool sent = await fixture.Execution.SendEmailsAsync();

        Assert.False(sent);
        Assert.True(rosterVisibleWhileSending, "la lista de correos debía estar cargada al momento de cancelar.");
        AssertStoppedAndClean(fixture.Execution);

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
            fixture.OutputFolder,
            DiscardedFolderPolicy.DefaultFolderName,
            ExecutionPdfFixture.PeriodYearFolder,
            ExecutionPdfFixture.PeriodMonthFolder,
            ExecutionPdfFixture.CompleteCedula + ".pdf");

        Assert.True(File.Exists(discarded), $"El PDF descartado debe seguir en el disco: {discarded}");
    }

    [Fact]
    public async Task Stopping_here_while_sending_with_the_list_visible_clears_it_and_leaves_the_rings_at_zero()
    {
        using ExecutionPdfFixture fixture = await LoadedLotWithListAsync();
        fixture.Dialog.StopResponse = true;

        bool rosterVisibleWhileSending = false;
        fixture.EmailBrowser.OnSend = _ =>
        {
            rosterVisibleWhileSending =
                fixture.Execution.HasEmailRoster && fixture.Execution.EmailProgressRows.Count > 0;
            fixture.Execution.StopHereCommand.Execute(null);
        };

        bool sent = await fixture.Execution.SendEmailsAsync();

        Assert.False(sent);
        Assert.True(rosterVisibleWhileSending, "la lista de correos debía estar cargada al momento de detener.");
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

    [Fact]
    public void The_email_panel_hides_the_counter_and_the_rows_when_the_list_is_empty()
    {
        StaTest.Run(() =>
        {
            using ExecutionViewModel screen = new(new ConfigurationReadinessGate());
            EmailProgressPanel panel = new() { DataContext = screen };

            panel.Measure(new Size(960, double.PositiveInfinity));
            panel.Arrange(new Rect(0, 0, 960, panel.DesiredSize.Height));
            panel.UpdateLayout();

            TextBlock counter = Assert.IsType<TextBlock>(panel.FindName("EmailCounterText"));
            ItemsControl rows = Assert.IsType<ItemsControl>(panel.FindName("EmailProgressList"));

            Assert.Equal(Visibility.Collapsed, counter.Visibility);
            Assert.Equal(Visibility.Collapsed, rows.Visibility);
        });
    }

    /// <summary>
    /// Deja un lote real con la fase 3 COMPLETADA, correo activo y dos destinatarios con correo: el listado de la
    /// sección «Envío de correos» se ve con filas y contadores.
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

    private static void AssertStoppedAndClean(ExecutionViewModel screen)
    {
        // S98(1): el listado de correos y sus contadores quedan vacíos.
        Assert.Empty(screen.EmailProgressRows);
        Assert.False(screen.HasEmailRoster);
        Assert.Equal(0, screen.EmailSentCount);
        Assert.Equal(0, screen.EmailPendingCount);
        Assert.True(string.IsNullOrWhiteSpace(screen.EmailCounterText), "el contador del envío debe quedar vacío.");

        // S98(2): los anillos y contadores de fases quedan en 0.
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
