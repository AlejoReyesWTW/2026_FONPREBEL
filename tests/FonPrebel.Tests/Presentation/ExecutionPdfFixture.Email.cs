using System.IO;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Database;
using FonPrebel.Presentation.ViewModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// Ayudas de la fase 4 en la corrida real de PDFs (T14): registrar destinatarios extra, leer lo persistido y
/// abrir una pantalla nueva sobre la misma base, como al reabrir la aplicación.
/// </summary>
internal sealed partial class ExecutionPdfFixture
{
    /// <summary>Registra un jubilado extra del lote con su PDF y su correo para los escenarios de la fase 4.</summary>
    internal async Task AddRecipientAsync(
        string cedula,
        string? email,
        PdfStatus pdfStatus = PdfStatus.GENERADO)
    {
        int batchId;

        using (AppDbContext context = Context())
        {
            batchId = context.Batches.Single().Id;
        }

        BatchOperationResult registered = await Recipients
            .RegisterAsync(batchId, [new RecipientRegistration(cedula, "JUBILADO " + cedula, email)]);

        Assert.True(registered.Succeeded, registered.Detail);

        if (pdfStatus != PdfStatus.PENDIENTE)
        {
            BatchOperationResult pdf = await Recipients.UpdatePdfStatusAsync(
                new RecipientPdfUpdate(
                    batchId,
                    cedula,
                    pdfStatus,
                    pdfStatus == PdfStatus.GENERADO ? Path.Combine(OutputFolder, cedula + ".pdf") : null));

            Assert.True(pdf.Succeeded, pdf.Detail);
        }
    }

    /// <summary>Lee un destinatario con un contexto nuevo: lo que se afirma es lo que quedó en la base.</summary>
    internal async Task<FonPrebel.Domain.Entities.BatchRecipient> ReadRecipientAsync(string cedula)
    {
        using AppDbContext context = Context();

        return await context.BatchRecipients.SingleAsync(row => row.Cedula == cedula);
    }

    /// <summary>Pantalla nueva sobre la misma base: simula abrir la aplicación de nuevo con el lote ya guardado.</summary>
    internal ExecutionViewModel CreateReopenedScreen() => new(
        Gate,
        stateQuery: _provider.GetRequiredService<IBatchStateQuery>(),
        configurationStore: Store,
        workbookReader: Reader,
        fillCalculator: Calculator,
        workbookWriter: Writer,
        confirmationDialog: Dialog,
        batchService: _provider.GetRequiredService<IBatchService>(),
        fingerprintService: _provider.GetRequiredService<IInputFingerprintService>(),
        phaseExecutionService: _provider.GetRequiredService<IPhaseExecutionService>(),
        pdfReportBuilder: Reports,
        recipientService: _provider.GetRequiredService<IBatchRecipientService>(),
        discardService: _provider.GetRequiredService<IBatchDiscardService>(),
        paths: Paths,
        emailSender: EmailSender,
        emailSettings: EmailStore,
        outlookSession: EmailSession);
}
