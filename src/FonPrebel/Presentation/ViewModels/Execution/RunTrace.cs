using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Enums;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// Texto de cada paso del recorrido (S17 y §2.29, spec 0.26): lo que la corrida leyó, cruzó, escribió y generó,
/// el cierre de cada fase con su resultado y lo que hizo el analista. Estas líneas ya no se muestran en la
/// pantalla Ejecución: se escriben en <c>ejecucion.log</c> y se leen en Logs.
/// </summary>
/// <remarks>
/// Sólo arma texto: los conteos vienen del cálculo y de la escritura, que son los que los conocen. Nombra los dos
/// libros como los nombra el analista —BASE y PLANILLA— y no inventa cifras que la corrida no haya producido.
/// </remarks>
internal static class RunTrace
{
    /// <summary>
    /// El analista dio play: queda registrado qué dos insumos y qué hojas se van a leer antes de abrir nada
    /// (§2.29 regla 3).
    /// </summary>
    internal static string Started(string basePath, string baseSheet, string planillaPath, string planillaSheet) =>
        $"El analista inició el proceso desde Ejecución — BASE «{basePath}» hoja «{baseSheet}» " +
        $"y PLANILLA «{planillaPath}» hoja «{planillaSheet}».";

    /// <summary>El lote de la corrida quedó abierto: el arranque del analista queda atado a su código.</summary>
    internal static string BatchOpened(string code) =>
        $"El analista inició el proceso — lote {code} abierto con las dos huellas de los insumos.";

    /// <summary>Paso de la fase 1: qué hoja de la BASE se leyó y cuántas filas trajo.</summary>
    internal static string BaseRead(WorkbookSheet source) =>
        $"Fase 1 · BASE leída: hoja «{source.SheetName}», {Rows(source.Count)}.";

    /// <summary>Paso de la fase 1: qué hoja de la PLANILLA se leyó y cuántas filas trajo.</summary>
    internal static string PlanillaRead(WorkbookSheet target) =>
        $"Fase 1 · PLANILLA leída: hoja «{target.SheetName}», {Rows(target.Count)}.";

    /// <summary>Paso de la fase 2: el cruce y cuántos grupos tiene la PLANILLA, completos y sin tocar.</summary>
    internal static string Crossed(PlanillaFillPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        return $"Fase 2 · cruce: {Plural(plan.Groups, "grupo", "grupos")} en la PLANILLA; " +
               $"completos: {plan.CompletedGroups}; sin tocar: {plan.UntouchedGroups.Count}.";
    }

    /// <summary>Paso de la fase 2: qué archivo se escribió y cuántas celdas, totales y combinaciones quedaron.</summary>
    internal static string PlanillaWritten(string fileName, WorkbookWriteResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return $"Fase 2 · PLANILLA escrita en «{fileName}»: {Plural(result.Applied, "celda", "celdas")}, " +
               $"{Plural(result.Formulae, "total", "totales")} y " +
               $"{Plural(result.Merged, "combinación", "combinaciones")}.";
    }

    /// <summary>Paso de la fase 3: cuántos PDFs se generaron sobre cuántos y en qué carpeta.</summary>
    internal static string PdfsGenerated(int generated, int total, string folder) =>
        $"Fase 3 · PDFs generados: {generated} de {Plural(total, "jubilado", "jubilados")} en «{folder}».";

    /// <summary>§2.30 r14: el lote queda abierto esperando el envío de correos.</summary>
    internal static string EmailsPending(string code) =>
        $"Fase 3 · el lote {Batch(code)} queda abierto esperando el envío de correos.";

    /// <summary>Paso de la fase 4: cuántos correos se enviaron, cuántos fallaron y cuántos estaban disponibles.</summary>
    internal static string EmailsSent(int sent, int failed, int available) =>
        $"Fase 4 · correos: {sent} enviados, {failed} fallidos, de {Plural(available, "disponible", "disponibles")}.";

    /// <summary>§2.29 regla 2: cada fase se cierra con su resultado y con lo que alcanzó a procesar.</summary>
    internal static string PhaseClosed(int phase, PhaseStatus status, int processed, int? total) =>
        $"Fase {phase} cerrada con resultado {status}: {processed} de " +
        $"{(total is int universe ? universe.ToString(System.Globalization.CultureInfo.InvariantCulture) : "sin universo")} " +
        "procesados.";

    /// <summary>§2.29 regla 3: «el usuario reanudó el proceso», con el lote y lo que dijo la recuperación.</summary>
    internal static string Resumed(string? batchCode, string outcome) =>
        $"El analista reanudó el proceso — lote {Batch(batchCode)}: {outcome}";

    /// <summary>§2.29 regla 3: el analista canceló la corrida, con su lote y lo que alcanzó la fase en curso.</summary>
    internal static string Cancelled(string? batchCode, int phase, int processed, int? total) =>
        $"El analista canceló la corrida — lote {Batch(batchCode)}: la fase {phase} quedó cerrada como CANCELADA " +
        $"con {processed} de {(total is int universe ? universe.ToString(System.Globalization.CultureInfo.InvariantCulture) : "sin universo")} procesados.";

    /// <summary>T15 (§2.27): el analista detuvo la corrida aquí sin borrar ni mover archivos.</summary>
    internal static string StoppedHere(string? batchCode, int phase, int processed, int? total) =>
        $"El analista detuvo la corrida aquí — lote {Batch(batchCode)}: la fase {phase} quedó cerrada como CANCELADA " +
        $"con {processed} de {(total is int universe ? universe.ToString(System.Globalization.CultureInfo.InvariantCulture) : "sin universo")} " +
        "procesados, sin borrar ni mover archivos.";

    /// <summary>§2.29 regla 3: el analista descartó el lote y qué pasó con sus archivos y su PLANILLA.</summary>
    internal static string Discarded(string batchCode, int markedDiscarded, BatchDiscardRestore restore, int problems) =>
        $"El analista descartó el lote {Batch(batchCode)} — {markedDiscarded} PDF(s) marcados DESCARTADO, " +
        $"restauración {restore}, {problems} pendiente(s).";

    /// <summary>Cantidad de filas en singular o plural, para no leer "1 filas".</summary>
    internal static string Rows(int count) =>
        $"{MoneyText.Count(count)} {(count == 1 ? "fila" : "filas")}";

    /// <summary>Combinaciones verticales: un grupo de una sola fila no combina nada (Anexo C.5).</summary>
    internal static int Combinations(PlanillaFillPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        return plan.Merges.Count(merge => merge.FirstRow != merge.LastRow);
    }

    /// <summary>Cantidad con su palabra en singular o plural, para no leer "1 totales".</summary>
    private static string Plural(int count, string singular, string plural) =>
        $"{MoneyText.Count(count)} {(count == 1 ? singular : plural)}";

    /// <summary>El código del lote; sin lote registrado se dice así en lugar de dejar el hueco.</summary>
    private static string Batch(string? batchCode) =>
        string.IsNullOrWhiteSpace(batchCode) ? "sin lote registrado" : batchCode;
}
