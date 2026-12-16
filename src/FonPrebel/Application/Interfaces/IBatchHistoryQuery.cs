using FonPrebel.Domain.Enums;

namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Consulta de sólo lectura de la sección Historial (§2.31, S85): todos los lotes guardados, del más
/// reciente al más antiguo, con su fecha visible, su estado, los conteos de correos y PDFs y las personas
/// de cada lote. Consultar no modifica, no borra, no reanuda y no envía nada.
/// </summary>
public interface IBatchHistoryQuery
{
    /// <summary>Lotes guardados con su detalle, del más reciente al más antiguo; vacío si no hay ninguno.</summary>
    Task<IReadOnlyList<BatchHistoryEntry>> ListBatchesAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Un lote del Historial: su fecha visible (la última ejecución, o la creación si no hay ejecuciones), su
/// estado, sus conteos y sus personas.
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
    IReadOnlyList<BatchHistoryRecipient> Recipients);

/// <summary>Conteos de correo del lote, uno por cada estado de envío (§4.4): un incierto no cuenta como enviado.</summary>
public sealed record BatchEmailCounts(int Sent, int Pending, int Sending, int Failed, int Uncertain);

/// <summary>Una persona del lote en el detalle del Historial, con su estado de correo y su motivo.</summary>
public sealed record BatchHistoryRecipient(
    string Cedula,
    string? FullName,
    string? Email,
    PdfStatus PdfStatus,
    SendStatus SendStatus,
    string? LastErrorMessage);
