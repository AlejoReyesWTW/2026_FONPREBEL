namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Lo que hace falta para descartar una corrida cancelada (§2.28 regla 9): el lote, su ejecución, el código del lote
/// y la raíz de la carpeta de descartados ya resuelta.
/// </summary>
/// <param name="BatchId">Lote de la corrida cancelada.</param>
/// <param name="ExecutionId">Ejecución que se canceló; es la que guarda el respaldo que usó la escritura.</param>
/// <param name="BatchCode">Código legible del lote: nombra su carpeta y aparece en la bitácora.</param>
/// <param name="DiscardedFolder">
/// Raíz de los PDFs descartados (§2.28 regla 12 y S163, spec 0.59), ya resuelta por
/// <see cref="Services.BatchFolderResolver.DiscardRoot"/>: la configurada o la subcarpeta «Descartados» dentro de
/// la carpeta de los PDFs.
/// </param>
/// <param name="BatchCreatedAtUtc">
/// Fecha de creación del lote en UTC: con ella —y no con la hora del descarte— se resuelve la carpeta del lote
/// descartado, <c>&lt;Descartados&gt;\AAAA\MES\DÍA\CÓDIGO</c> (S143).
/// </param>
public sealed record BatchDiscardRequest(
    int BatchId,
    int ExecutionId,
    string BatchCode,
    string DiscardedFolder,
    DateTime BatchCreatedAtUtc);

/// <summary>Cómo terminó la restauración de la PLANILLA (§2.28 regla 9).</summary>
public enum BatchDiscardRestore
{
    /// <summary>La corrida no llegó a escribir: no hay nada que restaurar y el archivo quedó como estaba.</summary>
    NothingToRestore = 0,

    /// <summary>La PLANILLA volvió a su ruta y con su nombre original, desde el respaldo de esa corrida.</summary>
    Restored = 1,

    /// <summary>Había respaldo pero la restauración no se pudo completar; el motivo está en los problemas.</summary>
    Failed = 2,
}

/// <summary>
/// Resultado de descartar una corrida cancelada. No borra nada: lo que informa es qué se movió, qué se marcó en la
/// base, dónde quedó la copia de evidencia y si la PLANILLA volvió a su lugar.
/// </summary>
/// <param name="MovedPdfs">Cantidad de PDFs que quedaron en la carpeta de descartados.</param>
/// <param name="MarkedDiscarded">Jubilados cuyo PDF quedó en <c>DESCARTADO</c> en la base.</param>
/// <param name="EvidencePath">Copia de la PLANILLA escrita, con fecha y hora; nula si la corrida no escribió.</param>
/// <param name="RestoredPath">Ruta original a la que volvió la PLANILLA; nula si no se restauró.</param>
/// <param name="Restore">Cómo terminó la restauración.</param>
/// <param name="Problems">Lo que no se pudo hacer, en palabras: nunca se informa como hecho (§2.28 regla 9).</param>
public sealed record BatchDiscardResult(
    int MovedPdfs,
    int MarkedDiscarded,
    string? EvidencePath,
    string? RestoredPath,
    BatchDiscardRestore Restore,
    IReadOnlyList<string> Problems)
{
    /// <summary>El descarte no pudo hacer todo lo que la regla 9 pide y la pantalla tiene que decirlo.</summary>
    public bool HasProblems => Problems.Count > 0;

    /// <summary>Resultado vacío: nada se movió, nada se marcó y no había nada que restaurar.</summary>
    public static BatchDiscardResult NothingDone { get; } = new(
        0,
        0,
        null,
        null,
        BatchDiscardRestore.NothingToRestore,
        Array.Empty<string>());
}

/// <summary>
/// Descarte de una corrida que el analista canceló (§2.28 regla 9). La aplicación no borra: mueve los PDFs a la
/// carpeta de descartados, los marca <c>DESCARTADO</c> en la base, guarda una copia de la PLANILLA escrita como
/// evidencia y devuelve la PLANILLA a su ruta y con su nombre original desde el respaldo de esa misma corrida. El
/// consolidado BASE no se toca nunca.
/// </summary>
public interface IBatchDiscardService
{
    /// <summary>
    /// Descarta la corrida. Nunca lanza por un archivo que no se puede mover o copiar: cada fallo vuelve en
    /// <see cref="BatchDiscardResult.Problems"/> con su motivo, y la restauración de la PLANILLA se intenta igual.
    /// </summary>
    Task<BatchDiscardResult> DiscardAsync(
        BatchDiscardRequest request,
        CancellationToken cancellationToken = default);
}
