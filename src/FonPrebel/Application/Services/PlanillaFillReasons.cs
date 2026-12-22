namespace FonPrebel.Application.Services;

/// <summary>
/// Motivos con los que el cálculo del llenado deja un grupo sin tocar (S55), escritos como los lee el analista
/// (S54): nombran la BASE y la PLANILLA, no «el Consolidado 1» ni «el Consolidado 2», y no terminan en punto
/// porque la línea de la bitácora que los envuelve agrega el suyo.
/// </summary>
/// <remarks>
/// S151: la BASE puede no traer el valor de una fila —la celda de <c>CUOTA MENSUAL</c> está vacía— y eso no es
/// lo mismo que traer un texto que no es un número. El motivo dice cuál de las dos cosas pasó y en qué hoja de
/// la BASE se buscó, porque el analista decide qué corregir con esa frase: 118 avisos de «no son números» sobre
/// una PLANILLA que llega vacía no dicen nada de lo que había que arreglar.
/// </remarks>
internal static class PlanillaFillReasons
{
    /// <summary>
    /// Motivo de una fila que no se completa porque su celda trae una fórmula guardada como texto. Es el caso
    /// real de la fila 212 de AGOSTO 2026, donde Excel muestra el texto <c>'=27711*2'</c> y no un número.
    /// </summary>
    public const string TextFormulaReason =
        "La celda tiene una fórmula guardada como texto; hay que convertirla en número antes de continuar";

    /// <summary>
    /// La PLANILLA ya trae un importe escrito en alguna celda del grupo: no se sobrescribe (Anexo H.5.5).
    /// </summary>
    public static string ConflictInPlanilla(int cells) =>
        cells == 1
            ? "La PLANILLA ya trae escrito otro valor en este grupo"
            : $"La PLANILLA ya trae escrito otro valor en {cells} celdas de este grupo";

    /// <summary>
    /// La hoja de la BASE no trae el valor de esa póliza: la celda de <c>CUOTA MENSUAL</c> está vacía.
    /// </summary>
    public static string BaseHasNoQuota(string sourceSheetName, string cedula, string poliza) =>
        $"La hoja «{sourceSheetName}» de la BASE no trae CUOTA MENSUAL de la póliza {poliza} de la cédula {cedula}: no se puede calcular el total";

    /// <summary>La BASE trae en <c>CUOTA MENSUAL</c> un texto que no es un importe.</summary>
    public static string BaseValuesAreNotNumbers(string cedula, string poliza) =>
        $"Los valores de CUOTA MENSUAL de la BASE para la póliza {poliza} de la cédula {cedula} no son números: no se puede calcular el total";

    /// <summary>La póliza de la PLANILLA no está en la hoja de la BASE (Anexo H.5.6).</summary>
    public static string NotFoundInBase(string sourceSheetName, string cedula, string poliza) =>
        $"No se encontró esta fila en la hoja «{sourceSheetName}» de la BASE (cédula {cedula}, póliza {poliza})";

    /// <summary>Distinta cantidad de filas entre los dos archivos (Anexo H.5.3 y C.6).</summary>
    public static string CountMismatch(string cedula, string poliza, int planillaRows, int baseRows) =>
        $"La póliza {poliza} de la cédula {cedula} tiene {planillaRows} fila(s) en la PLANILLA y {baseRows} en la BASE: no hay forma de saber qué valor corresponde a cada fila";
}
