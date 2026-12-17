using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.ViewModels.History;

/// <summary>
/// Una fila de la tabla del Historial (§2.31, S85): el lote con su código, su fecha, su estado con el mismo
/// texto y color que el resto de la aplicación, sus correos y sus PDFs, y su lista de personas. Cada fila se
/// expande y se colapsa por su cuenta y arranca colapsada.
/// </summary>
public sealed partial class HistoryBatchRow : ObservableObject
{
    [ObservableProperty]
    private bool _isExpanded;

    public HistoryBatchRow(BatchHistoryEntry entry, DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(entry);

        DateTime now = nowUtc ?? DateTime.UtcNow;

        BatchId = entry.BatchId;
        Code = entry.Code;
        DateText = ExecutionLabels.Date(entry.DateUtc);
        StatusText = ExecutionLabels.BatchStatusLabel(entry.Status);
        StatusColor = ExecutionLabels.BatchStatusColor(entry.Status);
        PeriodText = ExecutionLabels.Period(entry.PeriodYear, entry.PeriodMonth);
        EmailsText = ComposeEmails(entry.Emails);
        PdfsText = ComposePdfs(entry.PdfGeneratedCount, entry.TotalRecipientCount);
        SummaryText = $"Lote {Code} · {PeriodText} · {StatusText} · {EmailsText} · {PdfsText}";
        Recipients = entry.Recipients.Select(recipient => HistoryRecipientRow.From(recipient, now)).ToArray();
    }

    public int BatchId { get; }

    /// <summary>Código legible del lote.</summary>
    public string Code { get; }

    /// <summary>Fecha visible: la última ejecución o la creación, en hora local.</summary>
    public string DateText { get; }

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
}
