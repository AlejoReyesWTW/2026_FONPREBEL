using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.ViewModels.History;

/// <summary>
/// Una fila de la tabla del Historial (§2.31, S85 y S121): el lote con su código, su fecha, su estado con el
/// mismo texto y color que el resto de la aplicación, sus correos y sus PDFs, y su lista de personas. Cada fila
/// se expande y se colapsa por su cuenta y arranca colapsada.
/// </summary>
/// <remarks>
/// S121 y S130: la fila expone además sus dos únicas acciones —descargar el informe del lote y cancelar cualquier
/// lote que no esté completado ni cancelado—. Los comandos llegan de quien construye la fila; sin ellos la fila es
/// sólo lectura.
/// </remarks>
public sealed partial class HistoryBatchRow : ObservableObject
{
    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isDownloadingReport;

    public HistoryBatchRow(
        BatchHistoryEntry entry,
        DateTime? nowUtc = null,
        Func<HistoryBatchRow, Task>? downloadReport = null,
        Func<HistoryBatchRow, Task>? cancelBatch = null)
    {
        ArgumentNullException.ThrowIfNull(entry);

        DateTime now = nowUtc ?? DateTime.UtcNow;

        BatchId = entry.BatchId;
        Code = entry.Code;
        Status = entry.Status;
        DateText = ExecutionLabels.Date(entry.DateUtc);
        StatusText = ExecutionLabels.BatchStatusLabel(entry.Status);
        StatusColor = ExecutionLabels.BatchStatusColor(entry.Status);
        PeriodText = ExecutionLabels.Period(entry.PeriodYear, entry.PeriodMonth);
        PeriodYear = entry.PeriodYear;
        PeriodMonth = entry.PeriodMonth;
        CanCancel = !BatchStatusRules.IsTerminal(entry.Status);
        EmailsText = ComposeEmails(entry.Emails);
        PdfsText = ComposePdfs(entry.PdfGeneratedCount, entry.TotalRecipientCount);
        SummaryText = $"Lote {Code} · {PeriodText} · {StatusText} · {EmailsText} · {PdfsText}";
        Recipients = entry.Recipients.Select(recipient => HistoryRecipientRow.From(recipient, now)).ToArray();
        DownloadReportCommand = downloadReport is null
            ? null
            : new AsyncRelayCommand(() => DownloadReportOnceAsync(downloadReport), () => !IsDownloadingReport);
        CancelBatchCommand = cancelBatch is null ? null : new AsyncRelayCommand(() => cancelBatch(this));
    }

    public int BatchId { get; }

    /// <summary>Código legible del lote.</summary>
    public string Code { get; }

    /// <summary>Año del período del lote, el que nombra su carpeta de salida.</summary>
    public int PeriodYear { get; }

    /// <summary>Mes del período del lote, el que nombra su carpeta de salida.</summary>
    public int PeriodMonth { get; }

    /// <summary>Fecha visible: la última ejecución o la creación, en hora local.</summary>
    public string DateText { get; }

    /// <summary>Estado persistido del lote, el que decide si la fila ofrece «Cancelar lote» (S130).</summary>
    public BatchStatus Status { get; }

    /// <summary>Estado del lote con el mismo rótulo que el resto de la aplicación.</summary>
    public string StatusText { get; }

    /// <summary>Color del estado del lote, el mismo que el resto de la aplicación.</summary>
    public string StatusColor { get; }

    /// <summary>Periodo del lote como «Noviembre de 2026».</summary>
    public string PeriodText { get; }

    /// <summary>Conteo de correos como «0 enviados · 55 pendientes».</summary>
    public string EmailsText { get; }

    /// <summary>PDFs generados sobre el total de jubilados, como «61 de 61 PDFs».</summary>
    public string PdfsText { get; }

    /// <summary>Resumen de una línea del lote que se muestra al expandir la fila.</summary>
    public string SummaryText { get; }

    /// <summary>Personas del lote en el orden guardado (por cédula).</summary>
    public IReadOnlyList<HistoryRecipientRow> Recipients { get; }

    /// <summary>Verdadero cuando el lote tiene personas registradas.</summary>
    public bool HasRecipients => Recipients.Count > 0;

    /// <summary>
    /// S130: la fila ofrece «Cancelar lote» en todo estado no terminal; en COMPLETADO, CANCELADO,
    /// CANCELADO_POR_ANALISTA y TERMINADO_POR_ANALISTA la acción no aparece.
    /// </summary>
    public bool CanCancel { get; }

    /// <summary>Rótulo de la acción que cierra un lote con la corrida abierta (S121).</summary>
    public string CancelActionText => "Cancelar lote";

    /// <summary>
    /// Texto emergente del botón de Excel de la fila: nombra el lote cuyo informe se va a descargar (S121).
    /// </summary>
    public string ReportToolTip => $"Descargar reporte del lote {Code}";

    /// <summary>S121: descarga el informe del lote y abre su carpeta; nulo cuando la fila no trae acciones.</summary>
    public IAsyncRelayCommand? DownloadReportCommand { get; }

    /// <summary>S121: cancela el lote con la corrida abierta; nulo cuando la fila no trae acciones.</summary>
    public IAsyncRelayCommand? CancelBatchCommand { get; }

    /// <summary>Leyenda cuando el lote todavía no tiene personas.</summary>
    public string EmptyRecipientsText => "Este lote no tiene personas registradas.";

    /// <summary>Rótulo de los correos del lote: enviados y pendientes siempre, y los demás estados si aparecen.</summary>
    internal static string ComposeEmails(BatchEmailCounts counts)
    {
        ArgumentNullException.ThrowIfNull(counts);

        List<string> parts = new() { EmailPhaseNotices.Counter(counts.Sent, counts.Pending) };

        if (counts.Failed > 0)
        {
            parts.Add(Plural(counts.Failed, "fallido", "fallidos"));
        }

        if (counts.Uncertain > 0)
        {
            parts.Add(Plural(counts.Uncertain, "incierto", "inciertos"));
        }

        if (counts.Sending > 0)
        {
            parts.Add($"{counts.Sending} en envío");
        }

        return string.Join(" · ", parts);
    }

    /// <summary>Rótulo de los PDFs del lote: los generados sobre el total de jubilados.</summary>
    internal static string ComposePdfs(int generated, int total) => $"{generated} de {total} PDFs";

    private static string Plural(int value, string singular, string plural) =>
        $"{value} {(value == 1 ? singular : plural)}";

    /// <summary>
    /// R3-002: corre la descarga sólo si no hay otra en curso en esta fila y deja la bandera puesta mientras corre,
    /// así el botón queda deshabilitado hasta que termina.
    /// </summary>
    private async Task DownloadReportOnceAsync(Func<HistoryBatchRow, Task> downloadReport)
    {
        if (IsDownloadingReport)
        {
            return;
        }

        IsDownloadingReport = true;

        try
        {
            await downloadReport(this).ConfigureAwait(true);
        }
        finally
        {
            IsDownloadingReport = false;
        }
    }

    partial void OnIsDownloadingReportChanged(bool value) => DownloadReportCommand?.NotifyCanExecuteChanged();
}
