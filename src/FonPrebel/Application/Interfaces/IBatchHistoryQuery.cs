using FonPrebel.Domain.Enums;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Consulta de sólo lectura de la sección Historial (§2.31, S85 y S105): lotes guardados, del más reciente al
/// más antiguo, con su fecha visible, su estado, los conteos de correos y PDFs y las personas de cada lote.
/// Consultar no modifica, no borra, no reanuda y no envía nada.
/// </summary>
public interface IBatchHistoryQuery
{
    /// <summary>Lotes guardados con su detalle, del más reciente al más antiguo; vacío si no hay ninguno.</summary>
    Task<IReadOnlyList<BatchHistoryEntry>> ListBatchesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Una página del Historial consultada en la base: 10 lotes por página, del más reciente al más antiguo,
    /// filtrada por código de lote o por el correo de alguna persona. Los agregados de cada lote se calculan
    /// en la base y las entradas llegan sin sus personas: la lista de personas se pide aparte con
    /// <see cref="QueryRecipientsAsync"/> cuando el analista abre ese lote (S140).
    /// <paramref name="page"/> es 1-based; una página fuera de rango se ajusta a la última.
    /// </summary>
    Task<BatchHistoryPage> QueryPageAsync(
        int page,
        string? searchText = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Personas de un solo lote del Historial, en el orden guardado (por cédula), con su estado de correo, su
    /// motivo y los tiempos del último intento (S140). Es la consulta que se hace al expandir la fila del lote.
    /// </summary>
    Task<IReadOnlyList<BatchHistoryRecipient>> QueryRecipientsAsync(
        int batchId,
        CancellationToken cancellationToken = default);
}

/// <summary>Una página del Historial con su número, el conteo total de lotes que coinciden y el tamaño de página.</summary>
public sealed record BatchHistoryPage(
    IReadOnlyList<BatchHistoryEntry> Entries,
    int Page,
    int TotalCount,
    int PageSize)
{
    /// <summary>Tamaño de página del Historial (S105).</summary>
    public const int DefaultPageSize = 10;

    /// <summary>Total de páginas que ocupan los lotes que coinciden con la consulta; 0 si no hay ninguno.</summary>
    public int TotalPages => TotalCount <= 0 || PageSize <= 0 ? 0 : (TotalCount + PageSize - 1) / PageSize;
}

/// <summary>
/// Un lote del Historial: su fecha visible (la última ejecución, o la creación si no hay ejecuciones), su
/// estado, sus conteos y sus personas. En una página del Historial los conteos vienen calculados de la base y
/// la lista de personas llega vacía hasta que se pide con <see cref="IBatchHistoryQuery.QueryRecipientsAsync"/>.
/// </summary>
public sealed record BatchHistoryEntry(
    int BatchId,
    string Code,
    DateTime DateUtc,
    BatchStatus Status,
    int PeriodYear,
    int PeriodMonth,
    int PdfGeneratedCount,
    int TotalRecipientCount,
    BatchEmailCounts Emails,
    IReadOnlyList<BatchHistoryRecipient> Recipients,
    TimeSpan? Duration = null);

/// <summary>Conteos de correo del lote, uno por cada estado de envío (§4.4): un incierto no cuenta como enviado.</summary>
public sealed record BatchEmailCounts(int Sent, int Pending, int Sending, int Failed, int Uncertain);

/// <summary>
/// Una persona del lote en el detalle del Historial, con su estado de correo, su motivo y los tiempos del
/// último intento: cuándo empezó y cuánto tardó, cuando ya terminó.
/// </summary>
public sealed record BatchHistoryRecipient(
    string Cedula,
    string? FullName,
    string? Email,
    PdfStatus PdfStatus,
    SendStatus SendStatus,
    string? LastErrorMessage,
    DateTime? SendStartedAtUtc = null,
    int? SendDurationMs = null);
