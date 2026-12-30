using System.Collections.ObjectModel;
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
/// <para>
/// S121 y S130: la fila expone además sus dos únicas acciones —descargar el informe del lote y cancelar cualquier
/// lote que no esté completado ni cancelado—. Los comandos llegan de quien construye la fila; sin ellos la fila es
/// sólo lectura.
/// </para>
/// <para>
/// S139: el refresco automático del Historial reutiliza esta misma fila y la actualiza en el sitio con
/// <see cref="UpdateFrom"/>; las personas se reconcilian por cédula dentro de <see cref="Recipients"/>, de modo
/// que el árbol visual no se rehace y la selección y el foco sobreviven al refresco.
/// </para>
/// </remarks>
public sealed partial class HistoryBatchRow : ObservableObject
{
    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isDownloadingReport;

    private BatchStatus _status;
    private string _dateText = string.Empty;
    private string _statusText = string.Empty;
    private string _statusColor = string.Empty;
    private string _periodText = string.Empty;
    private int _periodYear;
    private int _periodMonth;
    private string _emailsText = string.Empty;
    private string _pdfsText = string.Empty;
    private string _summaryText = string.Empty;
    private readonly Func<HistoryBatchRow, Task>? _loadRecipients;
    private bool _canCancel;
    private bool _hasRecipients;
    private bool _hasLoadedRecipients;
    private bool _hasReport;

    public HistoryBatchRow(
        BatchHistoryEntry entry,
        DateTime? nowUtc = null,
        Func<HistoryBatchRow, Task>? downloadReport = null,
        Func<HistoryBatchRow, Task>? cancelBatch = null,
        Func<HistoryBatchRow, Task>? loadRecipients = null)
    {
        ArgumentNullException.ThrowIfNull(entry);

        BatchId = entry.BatchId;
        Code = entry.Code;
        Recipients = new ObservableCollection<HistoryRecipientRow>();
        // S158: el botón de descargar reporte sólo se habilita cuando el informe existe y está terminado.
        DownloadReportCommand = downloadReport is null
            ? null
            : new AsyncRelayCommand(() => DownloadReportOnceAsync(downloadReport), () => !IsDownloadingReport && HasReport);
        CancelBatchCommand = cancelBatch is null ? null : new AsyncRelayCommand(() => cancelBatch(this));
        _loadRecipients = loadRecipients;

        UpdateFrom(entry, nowUtc);
    }

    public int BatchId { get; }

    /// <summary>Código legible del lote.</summary>
    public string Code { get; }

    /// <summary>
    /// Año del período procesado. Ya no nombra la carpeta del lote —esa sale de su fecha de creación y de su
    /// código (S143)—, pero el período sigue a la vista en la fila y en el informe.
    /// </summary>
    public int PeriodYear
    {
        get => _periodYear;
        private set => SetProperty(ref _periodYear, value);
    }

    /// <summary>Mes del período procesado, el que se muestra en la fila y en el informe.</summary>
    public int PeriodMonth
    {
        get => _periodMonth;
        private set => SetProperty(ref _periodMonth, value);
    }

    /// <summary>Fecha visible: la última ejecución o la creación, en hora local.</summary>
    public string DateText
    {
        get => _dateText;
        private set => SetProperty(ref _dateText, value);
    }

    /// <summary>Estado persistido del lote, el que decide si la fila ofrece «Cancelar lote» (S130).</summary>
    public BatchStatus Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    /// <summary>Estado del lote con el mismo rótulo que el resto de la aplicación.</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>Color del estado del lote, el mismo que el resto de la aplicación.</summary>
    public string StatusColor
    {
        get => _statusColor;
        private set => SetProperty(ref _statusColor, value);
    }

    /// <summary>Periodo del lote como «Noviembre de 2026».</summary>
    public string PeriodText
    {
        get => _periodText;
        private set => SetProperty(ref _periodText, value);
    }

    /// <summary>Conteo de correos como «0 enviados · 55 pendientes».</summary>
    public string EmailsText
    {
        get => _emailsText;
        private set => SetProperty(ref _emailsText, value);
    }

    /// <summary>PDFs generados sobre el total de jubilados, como «61 de 61 PDFs».</summary>
    public string PdfsText
    {
        get => _pdfsText;
        private set => SetProperty(ref _pdfsText, value);
    }

    /// <summary>Resumen de una línea del lote que se muestra al expandir la fila.</summary>
    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    /// <summary>Personas del lote en el orden guardado (por cédula).</summary>
    public ObservableCollection<HistoryRecipientRow> Recipients { get; }

    /// <summary>Verdadero cuando el lote tiene personas registradas.</summary>
    public bool HasRecipients
    {
        get => _hasRecipients;
        private set => SetProperty(ref _hasRecipients, value);
    }

    /// <summary>
    /// S130: la fila ofrece «Cancelar lote» en todo estado no terminal; en COMPLETADO, CANCELADO,
    /// CANCELADO_POR_ANALISTA y TERMINADO_POR_ANALISTA la acción no aparece.
    /// </summary>
    public bool CanCancel
    {
        get => _canCancel;
        private set => SetProperty(ref _canCancel, value);
    }

    /// <summary>Rótulo de la acción que cierra un lote con la corrida abierta (S121).</summary>
    public string CancelActionText => "Cancelar lote";

    /// <summary>Texto emergente del botón de Excel: el lote a descargar (S121) o el motivo de su inactividad (S158).</summary>
    public string ReportToolTip =>
        HasReport ? $"Descargar reporte del lote {Code}" : $"El informe del lote {Code} todavía no está listo.";

    /// <summary>
    /// S158 (§2.12.2): verdadero cuando el informe del lote existe y está terminado; lo comprueba el disco en la
    /// ruta de informes, en cada carga y cada refresco. Mientras sea falso el botón queda inactivo.
    /// </summary>
    public bool HasReport
    {
        get => _hasReport;
        private set
        {
            if (SetProperty(ref _hasReport, value))
            {
                OnPropertyChanged(nameof(ReportToolTip));
                DownloadReportCommand?.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>S158: publica si el informe del lote ya está escrito; el botón se habilita con él.</summary>
    internal void SetReportAvailability(bool ready) => HasReport = ready;

    /// <summary>S121: descarga el informe del lote y abre su carpeta; nulo cuando la fila no trae acciones.</summary>
    public IAsyncRelayCommand? DownloadReportCommand { get; }

    /// <summary>S121: cancela el lote con la corrida abierta; nulo cuando la fila no trae acciones.</summary>
    public IAsyncRelayCommand? CancelBatchCommand { get; }
    /// <summary>
    /// S140: verdadero cuando las personas del lote ya llegaron de la consulta. Mientras sea falso la fila está
    /// cargando sus personas y lo dice en <see cref="EmptyRecipientsText"/>; al llegar y no haber ninguna, dice
    /// que no hay personas.
    /// </summary>
    public bool HasLoadedRecipients
    {
        get => _hasLoadedRecipients;
        private set
        {
            if (SetProperty(ref _hasLoadedRecipients, value))
            {
                OnPropertyChanged(nameof(EmptyRecipientsText));
            }
        }
    }

    /// <summary>Leyenda del detalle cuando no hay personas que mostrar: cargando o sin personas.</summary>
    public string EmptyRecipientsText => HasLoadedRecipients ? "Sin personas" : "Cargando personas…";

    /// <summary>Verdadero mientras la consulta de personas de este lote está en curso.</summary>
    internal bool IsLoadingRecipients { get; private set; }

    /// <summary>
    /// S139: actualiza esta misma fila con el lote que llegó del refresco. Las celdas cuyo valor no cambió no
    /// emiten ningún aviso —la selección de texto y el foco se conservan—. S140: las personas no vienen en la
    /// página; se ponen al día con <see cref="ApplyRecipients"/> cuando llegan de la consulta del lote abierto.
    /// La expansión de la fila es del analista y no se toca aquí.
    /// </summary>
    public void UpdateFrom(BatchHistoryEntry entry, DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(entry);

        _ = nowUtc;

        DateText = ExecutionLabels.Date(entry.DateUtc);
        Status = entry.Status;
        StatusText = ExecutionLabels.BatchStatusLabel(entry.Status);
        StatusColor = ExecutionLabels.BatchStatusColor(entry.Status);
        PeriodYear = entry.PeriodYear;
        PeriodMonth = entry.PeriodMonth;
        PeriodText = ExecutionLabels.Period(entry.PeriodYear, entry.PeriodMonth);
        CanCancel = !BatchStatusRules.IsTerminal(entry.Status);
        EmailsText = ComposeEmails(entry.Emails);
        PdfsText = ComposePdfs(entry.PdfGeneratedCount, entry.TotalRecipientCount);
        DurationText = FonPrebel.Domain.ValueObjects.ElapsedTimeText.Format(entry.Duration);
        SummaryText = $"Lote {Code} · {PeriodText} · {StatusText} · {EmailsText} · {PdfsText}";

        // S140: los agregados del lote se actualizan en el sitio, pero las personas no vienen en la página.
        // Se ponen al día con ApplyRecipients cuando llegan de la consulta del lote abierto.
    }

    /// <summary>
    /// S140: publica las personas que llegaron de la consulta del lote y las reconcilia por cédula con las que
    /// ya estaban, de modo que la fila de cada persona conserva su instancia y sólo cambia lo que cambió.
    /// </summary>
    public void ApplyRecipients(IReadOnlyList<BatchHistoryRecipient> recipients, DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(recipients);

        SyncRecipients(recipients, nowUtc ?? DateTime.UtcNow);
        HasLoadedRecipients = true;
    }

    /// <summary>Marca el comienzo de la consulta de personas del lote (S140).</summary>
    internal void BeginRecipientsLoad() => IsLoadingRecipients = true;

    /// <summary>Marca el final de la consulta de personas del lote (S140).</summary>
    internal void EndRecipientsLoad() => IsLoadingRecipients = false;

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
    /// S139: deja <see cref="Recipients"/> con las personas del lote en su orden, reutilizando la fila que ya
    /// existía para cada cédula. Sin altas ni bajas la colección no se toca y la vista no se entera.
    /// </summary>
    private void SyncRecipients(IReadOnlyList<BatchHistoryRecipient> recipients, DateTime now)
    {
        Dictionary<string, HistoryRecipientRow> reusable = new(StringComparer.Ordinal);

        foreach (HistoryRecipientRow row in Recipients)
        {
            reusable[row.Cedula] = row;
        }

        for (int index = 0; index < recipients.Count; index++)
        {
            BatchHistoryRecipient recipient = recipients[index];

            if (reusable.Remove(recipient.Cedula, out HistoryRecipientRow? row))
            {
                row.UpdateFrom(recipient, now);
                MoveTo(row, index);
                continue;
            }

            HistoryRecipientRow created = HistoryRecipientRow.From(recipient, now);
            Recipients.Insert(Math.Min(index, Recipients.Count), created);
        }

        foreach (HistoryRecipientRow stale in reusable.Values)
        {
            Recipients.Remove(stale);
        }

        HasRecipients = Recipients.Count > 0;
    }

    /// <summary>Coloca la fila en su posición sin sacarla de la lista cuando ya está donde debe.</summary>
    private void MoveTo(HistoryRecipientRow row, int index)
    {
        int current = Recipients.IndexOf(row);

        if (current >= 0 && current != index)
        {
            Recipients.Move(current, index);
        }
    }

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

    /// <summary>S140: al abrir la fila se piden las personas de ese lote; al cerrarla no se gasta nada.</summary>
    partial void OnIsExpandedChanged(bool value)
    {
        if (!value || _loadRecipients is null)
        {
            return;
        }

        _ = LoadRecipientsSafelyAsync(_loadRecipients);
    }

    private async Task LoadRecipientsSafelyAsync(Func<HistoryBatchRow, Task> load)
    {
        try
        {
            await load(this).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // La consulta real ya reporta el fallo y devuelve una lista vacía; aquí sólo se evita que un
            // delegado ajeno deje una tarea sin observar.
            _ = exception;
        }
    }
}
