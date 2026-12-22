using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// La escritura de los PDFs de la fase 3 desde la pantalla Ejecución (T1, S12, S111, S112, S143): un archivo por
/// jubilado con su nombre en la carpeta del lote —la misma del respaldo y del informe—, uno por uno, con su estado
/// en el lote y sin detenerse por un archivo que falla.
/// </summary>
/// <remarks>
/// Vive aparte de <c>ExecutionViewModel.RunPdf.cs</c> para que el archivo de la fase quede corto, como pide S2.
/// El punto de control de la cancelación (§2.27 regla 5) se consulta entre dos PDFs, nunca dentro de la escritura
/// de uno.
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>
    /// Genera y guarda el PDF de cada jubilado, uno por uno. Un archivo que falla no detiene a los demás: queda
    /// su estado en el lote con el motivo y se sigue con el siguiente.
    /// </summary>
    /// <returns>Cuántos PDFs quedaron escritos, o nulo cuando el analista canceló la corrida entre dos PDFs.</returns>
    private async Task<int?> WritePdfsAsync(
        PdfTools pdfTools,
        int batchId,
        PdfReportDocumentSet documents,
        string batchFolder,
        EmailSendPeriod period)
    {
        int year = period.Year;
        int month = period.MonthNumber;
        int generated = 0;
        int attempted = 0;

        foreach (PdfReportRetiree retiree in documents.Retirees)
        {
            PdfReportRetiree document = retiree;

            // La generación y el cifrado corren fuera del hilo de la pantalla: la interfaz no se congela (§3).
            // La carpeta del lote llegó resuelta: todos los PDFs, el respaldo y el informe caen en la misma.
            PdfReportFileResult file = await Task
                .Run(() => PdfReportFiles.Write(pdfTools.Reports, document, year, month, batchFolder))
                .ConfigureAwait(true);

            if (file.Saved)
            {
                generated++;
            }

            attempted++;

            PdfProgressText = PdfNotices.PdfsProgress(generated, documents.Retirees.Count);
            HasPdfProgress = true;
            await SavePdfStatusAsync(pdfTools, batchId, retiree.Cedula, file).ConfigureAwait(true);

            if (file.Saved)
            {
                Log.Information(
                    "Proceso desde Ejecución: PDF del jubilado {Orden} de {Total} generado en la carpeta de salida",
                    attempted,
                    documents.Retirees.Count);
            }
            else
            {
                Log.Warning(
                    "Proceso desde Ejecución: no se pudo escribir el PDF del jubilado {Orden}: {Motivo}",
                    attempted,
                    file.Reason);
            }

            // §2.27 regla 5: punto de control entre dos PDFs; nunca dentro de la escritura de uno.
            if (await StopsForCancelAsync(3, generated, documents.Retirees.Count).ConfigureAwait(true))
            {
                return null;
            }
        }

        return generated;
    }

    /// <summary>
    /// Guarda el estado del PDF de un jubilado: generado con su ruta, o fallido con el motivo. Nunca se guarda
    /// la contraseña del archivo.
    /// </summary>
    private async Task SavePdfStatusAsync(PdfTools pdfTools, int batchId, string cedula, PdfReportFileResult file)
    {
        RecipientPdfUpdate update = file.Saved
            ? new RecipientPdfUpdate(batchId, cedula, PdfStatus.GENERADO, file.Path)
            : new RecipientPdfUpdate(batchId, cedula, PdfStatus.FALLIDO, PdfPath: null, ErrorMessage: file.Reason);

        BatchOperationResult result = await pdfTools.Recipients.UpdatePdfStatusAsync(update).ConfigureAwait(true);

        if (!result.Succeeded)
        {
            Log.Warning(
                "Proceso desde Ejecución: no se pudo guardar el estado del PDF de un jubilado — {Motivo}",
                result.Detail);
        }
    }

    /// <summary>Deja como fallidos a los jubilados que no tienen documento, con el motivo que explica por qué.</summary>
    private async Task SaveWithoutDocumentStatusAsync(
        PdfTools pdfTools,
        int batchId,
        PdfReportDocumentSet documents)
    {
        foreach (PdfReportWithoutDocument skipped in documents.WithoutDocument)
        {
            RecipientPdfUpdate update = new(
                batchId,
                skipped.Cedula,
                PdfStatus.FALLIDO,
                PdfPath: null,
                ErrorMessage: skipped.Reason);

            BatchOperationResult result = await pdfTools.Recipients.UpdatePdfStatusAsync(update).ConfigureAwait(true);

            if (!result.Succeeded)
            {
                Log.Warning(
                    "Proceso desde Ejecución: no se pudo guardar el motivo del jubilado sin documento — {Motivo}",
                    result.Detail);
            }
        }
    }
}
