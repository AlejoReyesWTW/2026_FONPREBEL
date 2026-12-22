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
/// Fase 3 desde la pantalla Ejecución (T1, S12, S143): con la PLANILLA que la fase 2 acaba de escribir, arma un
/// documento por cédula, lo genera cifrado con la cédula, lo guarda con el nombre del jubilado en la carpeta del
/// lote —<c>&lt;raíz&gt;\AAAA\MES\DÍA\&lt;código del lote&gt;</c>, la misma del respaldo y del informe— y deja el
/// resultado de cada jubilado en el lote.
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
        EnterPhase(3);

        PhaseProgress writing = RunProgress.For(3);

        // §2.27 regla 5: punto de control antes de empezar la fase, después de la escritura de la PLANILLA.
        if (await StopsForCancelAsync(3).ConfigureAwait(true))
        {
            return false;
        }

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

        EmailSendPeriod period = settings.Period;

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
        string? batchCode = _batch?.Code;

        if (pdfTools is null)
        {
            return await FailPdfPhaseAsync(
                PdfNotices.ToolsMissingDetail,
                PdfNotices.ToolsMissingOutcome,
                "SIN_PIEZAS").ConfigureAwait(true);
        }

        if (batchId is not int batch || string.IsNullOrWhiteSpace(batchCode))
        {
            return await FailPdfPhaseAsync(PdfNotices.NoBatchDetail, PdfNotices.NoBatchOutcome, "SIN_LOTE")
                .ConfigureAwait(true);
        }

        // S143: la carpeta se resuelve UNA vez, con la fecha de creación del lote y no con la hora de cada archivo.
        string batchFolder = BatchFolderResolver.BatchFolder(
            folder,
            _batch!.CreatedAtUtc.ToLocalTime(),
            batchCode);

        try
        {
            PdfReportFiles.EnsureFolder(batchFolder);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return await FailPdfPhaseAsync(
                PdfNotices.FolderFailedDetail(exception.Message),
                PdfNotices.FolderFailedOutcome(batchFolder, exception.Message),
                "CARPETA",
                documents.Total).ConfigureAwait(true);
        }

        writing.MarkClosed(PhaseSubprocess.Phase3ChecksOutputFolder);

        // El lote guarda a sus jubilados antes de tener el resultado de cada uno: la clave (lote, cédula) es
        // única y sin destinatario no hay dónde escribir el estado del PDF (§3, punto 6).
        // El correo del jubilado sale de la columna CORREO ELECTRÓNICO de la PLANILLA (Anexo B.4, B1); si la hoja
        // no la trae o la celda viene vacía, queda nulo y el envío se comporta como antes.
        BatchOperationResult registered = await pdfTools.Recipients
            .RegisterAsync(
                batch,
                [.. documents.Retirees
                    .Select(retiree => new RecipientRegistration(retiree.Cedula, retiree.FullName, retiree.Email))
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

        int? writtenPdfs = await WritePdfsAsync(pdfTools, batch, documents, batchFolder, period)
            .ConfigureAwait(true);

        if (writtenPdfs is null)
        {
            // La cancelación ya cerró la fase con lo que alcanzó a generarse: no se reescribe su resultado.
            return false;
        }

        int generated = writtenPdfs.Value;
        int failed = documents.Retirees.Count - generated;

        await SaveWithoutDocumentStatusAsync(pdfTools, batch, documents).ConfigureAwait(true);

        writing.MarkClosed(PhaseSubprocess.Phase3GeneratesPdfs);
        writing.MarkClosed(PhaseSubprocess.Phase3ProtectsPdfs);
        writing.MarkClosed(PhaseSubprocess.Phase3SavesPdfs);

        // S84 (§3 Fase 3): la fase queda COMPLETADA cuando se generaron todos los PDFs posibles, aunque queden
        // jubilados sin documento —esos no podían generarse—; queda Fallida sólo si falla la generación o la
        // escritura de alguno de los documentos posibles.
        bool complete = failed == 0;
        int withoutDocument = documents.WithoutDocument.Count;

        PdfProgressText = PdfNotices.PdfsProgress(generated, documents.Retirees.Count);
        HasPdfProgress = true;

        // §2.29 regla 3: el paso se escribe antes de cerrar la fase, para que el archivo siga la corrida en
        // orden y no muestre el cierre primero.
        LogStep(RunTrace.PdfsGenerated(generated, documents.Retirees.Count, batchFolder));

        if (complete)
        {
            string detail = withoutDocument == 0
                ? PdfNotices.Complete(generated, batchFolder)
                : PdfNotices.CompleteWithWarning(generated, batchFolder, withoutDocument);

            if (await RecordPhaseCompletedAsync(3, generated, documents.Total).ConfigureAwait(true))
            {
                writing.MarkClosed(PhaseSubprocess.Phase3RecordsRecipients);
            }

            writing.MarkFinished();
            PdfPhase.Complete(detail);
            ShowPdfOutcome(withoutDocument == 0
                ? detail
                : PdfNotices.CompleteWithWarningOutcome(generated, batchFolder, withoutDocument));
        }
        else
        {
            string detail = PdfNotices.Incomplete(generated, documents.Retirees.Count, withoutDocument, failed);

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
                withoutDocument,
                failed));
        }

        return true;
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
