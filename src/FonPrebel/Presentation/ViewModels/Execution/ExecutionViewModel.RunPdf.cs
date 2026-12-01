using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Fase 3 desde la pantalla Ejecución (T1, S12): con la PLANILLA que la fase 2 acaba de escribir, arma un
/// documento por cédula, lo genera cifrado con la cédula, lo guarda como <c>{cédula}.pdf</c> en la carpeta de
/// salida y deja el resultado de cada jubilado en el lote.
/// </summary>
/// <remarks>
/// <para>
/// La hoja se vuelve a leer después de la escritura: el PDF muestra lo que quedó en el archivo, no lo que la
/// fase 1 leyó antes. El documento no calcula nada —los importes son los de la planilla— y un jubilado con una
/// fila sin completar no recibe documento: su motivo va a la bitácora y su estado al lote (§3).
/// </para>
/// <para>
/// Sin carpeta de salida configurada la fase se omite y se informa, y la corrida termina bien después de la
/// fase 2 (§2.24.1): la falta de un campo opcional no puede romper el proceso. El avance de la fase son los
/// PDFs generados sobre el total (§3, punto 5).
/// </para>
/// </remarks>
public sealed partial class ExecutionViewModel
{
    private readonly IPdfReportBuilder? _pdfReports;
    private readonly IBatchRecipientService? _recipients;

    /// <summary>Fase 3 — PDFs: un documento por jubilado, cifrado con su cédula.</summary>
    public RunPhaseItem PdfPhase { get; } = new(3, "PDFs");

    /// <summary>Avance de la fase 3 en palabras: «3 de 4 PDFs».</summary>
    [ObservableProperty]
    private string _pdfProgressText = string.Empty;

    /// <summary>Hay un avance de PDFs que mostrar: la fase 3 ya empezó a contar.</summary>
    [ObservableProperty]
    private bool _hasPdfProgress;

    /// <summary>
    /// Resultado de la fase 3, en su propia línea: qué se generó, cuántos jubilados quedaron sin documento y
    /// por qué se omitió la fase cuando faltó la carpeta de salida.
    /// </summary>
    [ObservableProperty]
    private string _pdfOutcomeText = string.Empty;

    /// <summary>La fase 3 dejó algo que decir: documentos generados, jubilados sin documento u omisión.</summary>
    [ObservableProperty]
    private bool _hasPdfOutcome;

    /// <summary>
    /// Fase 3: se corre después de que la fase 2 escribió y verificó la PLANILLA. Devuelve falso sólo cuando la
    /// fase no pudo seguir; una fase omitida deja la corrida en pie.
    /// </summary>
    private async Task<bool> GeneratePdfsAsync(RunTools tools, RunSettings settings)
    {
        PdfPhase.Begin();

        PhaseProgress writing = RunProgress.For(3);
        string? folder = await ReadTextAsync(tools, AppConfigurationKeys.OutputFolder).ConfigureAwait(true);

        if (string.IsNullOrWhiteSpace(folder))
        {
            // §2.24.1: sin carpeta de salida la fase no se ejecuta y el proceso termina después de la fase 2.
            OmitPdfPhase(PdfNotices.NoOutputFolderDetail, PdfNotices.NoOutputFolderOutcome);
            await RecordPhaseCancelledAsync(3, PdfNotices.OmittedCode, PdfNotices.NoOutputFolderReason, 0, null)
                .ConfigureAwait(true);
            Log.Information(
                "Proceso desde Ejecución: fase 3 omitida — no hay carpeta de salida configurada; no se generaron PDFs");

            return true;
        }

        WorkbookSheet? written = await ReadWrittenPlanillaAsync(tools, settings).ConfigureAwait(true);

        if (written is null)
        {
            return false;
        }

        PdfReportDocumentSet documents = PdfReportDocuments.From(written);

        if (documents.IsBlocked)
        {
            string issues = string.Join(" ", documents.BlockingIssues);

            PdfPhase.Fail(PdfNotices.MissingColumnsDetail);
            ShowPdfOutcome(PdfNotices.MissingColumnsOutcome(issues));
            await RecordPhaseFailedAsync(3, "COLUMNAS", issues).ConfigureAwait(true);
            Log.Warning("Proceso desde Ejecución: no se pueden armar los PDFs — {Motivo}", issues);

            return false;
        }

        if (documents.Total == 0)
        {
            OmitPdfPhase(PdfNotices.NoRetireesDetail, PdfNotices.NoRetireesOutcome);
            await RecordPhaseCancelledAsync(3, PdfNotices.OmittedCode, PdfNotices.NoRetireesReason, 0, 0)
                .ConfigureAwait(true);
            Log.Information("Proceso desde Ejecución: fase 3 omitida — la PLANILLA no trae jubilados");

            return true;
        }

        await RecordPhaseStartedAsync(3, documents.Total).ConfigureAwait(true);

        PdfTools? pdfTools = ResolvePdfTools();
        int? batchId = _batch?.BatchId;

        if (pdfTools is null)
        {
            return await FailPdfPhaseAsync(
                PdfNotices.ToolsMissingDetail,
                PdfNotices.ToolsMissingOutcome,
                "SIN_PIEZAS").ConfigureAwait(true);
        }

        if (batchId is not int batch)
        {
            return await FailPdfPhaseAsync(PdfNotices.NoBatchDetail, PdfNotices.NoBatchOutcome, "SIN_LOTE")
                .ConfigureAwait(true);
        }

        try
        {
            PdfReportFiles.EnsureFolder(folder);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return await FailPdfPhaseAsync(
                PdfNotices.FolderFailedDetail(exception.Message),
                PdfNotices.FolderFailedOutcome(folder, exception.Message),
                "CARPETA",
                documents.Total).ConfigureAwait(true);
        }

        writing.MarkClosed(PhaseSubprocess.Phase3ChecksOutputFolder);

        // El lote guarda a sus jubilados antes de tener el resultado de cada uno: la clave (lote, cédula) es
        // única y sin destinatario no hay dónde escribir el estado del PDF (§3, punto 6).
        BatchOperationResult registered = await pdfTools.Recipients
            .RegisterAsync(
                batch,
                [.. documents.Retirees
                    .Select(retiree => new RecipientRegistration(retiree.Cedula, retiree.FullName))
                    .Concat(documents.WithoutDocument
                        .Select(skipped => new RecipientRegistration(skipped.Cedula)))])
            .ConfigureAwait(true);

        if (!registered.Succeeded)
        {
            string reason = registered.Detail ?? "la base local no respondió";

            return await FailPdfPhaseAsync(
                PdfNotices.RegistrationFailedDetail(reason),
                PdfNotices.RegistrationFailedOutcome(reason),
                "DESTINATARIOS",
                documents.Total).ConfigureAwait(true);
        }

        // El motivo de cada jubilado sin documento va a la bitácora que se revisa para decidir qué corregir.
        foreach (PdfReportWithoutDocument skipped in documents.WithoutDocument)
        {
            InconsistencyLog.Write(Log.Logger, PdfNotices.WithoutDocumentLine(written.SheetName, skipped));
        }

        int generated = await WritePdfsAsync(pdfTools, batch, documents, folder).ConfigureAwait(true);
        int failed = documents.Retirees.Count - generated;

        await SaveWithoutDocumentStatusAsync(pdfTools, batch, documents).ConfigureAwait(true);

        writing.MarkClosed(PhaseSubprocess.Phase3GeneratesPdfs);
        writing.MarkClosed(PhaseSubprocess.Phase3ProtectsPdfs);
        writing.MarkClosed(PhaseSubprocess.Phase3SavesPdfs);

        bool complete = failed == 0 && documents.WithoutDocument.Count == 0;

        PdfProgressText = PdfNotices.PdfsProgress(generated, documents.Retirees.Count);
        HasPdfProgress = true;

        if (complete)
        {
            if (await RecordPhaseCompletedAsync(3, generated, documents.Total).ConfigureAwait(true))
            {
                writing.MarkClosed(PhaseSubprocess.Phase3RecordsRecipients);
            }

            writing.MarkFinished();
            PdfPhase.Complete(PdfNotices.Complete(generated, folder));
            ShowPdfOutcome(PdfNotices.Complete(generated, folder));
        }
        else
        {
            string detail = PdfNotices.Incomplete(generated, documents.Retirees.Count, documents.WithoutDocument.Count, failed);

            if (await RecordPhaseFailedAsync(3, "PDF_INCOMPLETO", detail, documents.Total).ConfigureAwait(true))
            {
                // El resultado de cada jubilado sí quedó guardado, incluso el de quienes no tienen documento: la
                // parte que deja registrado ese resultado está hecha, y lo que falta es el documento de algunos.
                writing.MarkClosed(PhaseSubprocess.Phase3RecordsRecipients);
            }

            PdfPhase.Fail(detail);
            ShowPdfOutcome(PdfNotices.IncompleteOutcome(
                generated,
                documents.Retirees.Count,
                documents.WithoutDocument.Count,
                failed));
        }

        Log.Information(
            "Proceso desde Ejecución: fase 3 terminada — {Generados} PDF(s) generados, {SinDocumento} jubilado(s) " +
            "sin documento, {Fallidos} archivo(s) sin escribir",
            generated,
            documents.WithoutDocument.Count,
            failed);

        return true;
    }

    /// <summary>
    /// Genera y guarda el PDF de cada jubilado, uno por uno. Un archivo que falla no detiene a los demás: queda
    /// su estado en el lote con el motivo y se sigue con el siguiente.
    /// </summary>
    /// <returns>Cuántos PDFs quedaron escritos.</returns>
    private async Task<int> WritePdfsAsync(
        PdfTools pdfTools,
        int batchId,
        PdfReportDocumentSet documents,
        string folder)
    {
        int year = _batch?.Period.Year ?? DateTime.Now.Year;
        int month = _batch?.Period.Month ?? DateTime.Now.Month;
        int generated = 0;
        int attempted = 0;

        foreach (PdfReportRetiree retiree in documents.Retirees)
        {
            PdfReportRetiree document = retiree;

            // La generación y el cifrado corren fuera del hilo de la pantalla: la interfaz no se congela (§3).
            PdfReportFileResult file = await Task
                .Run(() => PdfReportFiles.Write(pdfTools.Reports, document, year, month, folder))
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

    /// <summary>Vuelve a leer la hoja de la PLANILLA que la fase 2 acaba de escribir.</summary>
    private async Task<WorkbookSheet?> ReadWrittenPlanillaAsync(RunTools tools, RunSettings settings)
    {
        try
        {
            return await Task
                .Run(() => tools.Workbooks.ReadSheet(settings.PlanillaPath, settings.PlanillaSheet))
                .ConfigureAwait(true);
        }
        catch (WorkbookReadException error)
        {
            PdfPhase.Fail(PdfNotices.ReadFailedDetail(error.Message));
            ShowPdfOutcome(PdfNotices.ReadFailedOutcome(error.Message));
            await RecordPhaseFailedAsync(3, "LECTURA", error.Message).ConfigureAwait(true);
            Log.Warning("Proceso desde Ejecución: no se pudo releer la PLANILLA para los PDFs — {Motivo}", error.Message);

            return null;
        }
    }

    /// <summary>Marca la fase 3 como omitida: sus partes quedan cerradas y en ámbar, y la pantalla dice el motivo.</summary>
    private void OmitPdfPhase(string detail, string outcome)
    {
        RunProgress.MarkPhaseOmitted(3);
        RunProgress.For(3).MarkFinished();
        PdfPhase.Omit(detail);
        HasPdfProgress = false;
        ShowPdfOutcome(outcome);
    }

    /// <summary>La fase 3 no pudo seguir: se cierra con su código y el motivo, y la pantalla no afirma que salió bien.</summary>
    private async Task<bool> FailPdfPhaseAsync(string detail, string outcome, string code, int? totalCount = null)
    {
        PdfPhase.Fail(detail);
        ShowPdfOutcome(outcome);
        await RecordPhaseFailedAsync(3, code, detail, totalCount).ConfigureAwait(true);
        Log.Warning("Proceso desde Ejecución: fase 3 detenida — {Motivo}", detail);

        return false;
    }

    /// <summary>
    /// Publica el resultado de la fase 3 en su propia línea, debajo del de la fase 2: el analista lee las dos
    /// cosas sin que la fase 3 reescriba lo que la fase 2 ya informó de la PLANILLA.
    /// </summary>
    private void ShowPdfOutcome(string outcome)
    {
        PdfOutcomeText = outcome;
        HasPdfOutcome = outcome.Length > 0;
    }

    /// <summary>Las piezas propias de la fase 3; sin ellas la fase no puede empezar.</summary>
    private PdfTools? ResolvePdfTools() =>
        _pdfReports is null || _recipients is null ? null : new PdfTools(_pdfReports, _recipients);

    /// <summary>Lo que la fase 3 necesita para generar los documentos y dejar su resultado.</summary>
    private sealed record PdfTools(IPdfReportBuilder Reports, IBatchRecipientService Recipients);
}
