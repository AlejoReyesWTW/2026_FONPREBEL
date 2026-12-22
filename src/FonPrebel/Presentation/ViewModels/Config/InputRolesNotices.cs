namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// S154: los textos con que las dos pantallas dicen el mismo hallazgo de contenido. Viven juntos —y fuera de
/// <c>ExecutionNotices</c>, que ya está en el tope de 400 líneas que fija S2— para que Configuración y Ejecución
/// nombren el intercambio con las mismas palabras.
/// </summary>
/// <remarks>
/// Todos nombran archivo, hoja y columna, y ninguno usa datos del negocio: no hay cédulas, nombres, pólizas ni
/// importes. Los campos de Configuración dicen qué libro llegó a cada uno; las leyendas de Ejecución dicen además
/// dónde se corrige.
/// </remarks>
internal static class InputRolesNotices
{
    /// <summary>S154: los dos insumos están intercambiados. Es el texto acordado con el analista.</summary>
    internal const string Swapped =
        "Has puesto la planilla como Consolidado 1 y el consolidado como Consolidado 2: intercámbialos.";

    /// <summary>S154: en el Consolidado 1 está la planilla que se rellena.</summary>
    internal static string PlanillaAsConsolidated1(string fileName, string sheetName) =>
        $"La hoja «{sheetName}» de «{fileName}» es la planilla que se rellena: el Consolidado 1 debe ser el Excel anual con los importes.";

    /// <summary>S154: en el Consolidado 2 está el Excel anual con los importes.</summary>
    internal static string BaseAsConsolidated2(string fileName, string sheetName) =>
        $"La hoja «{sheetName}» de «{fileName}» es el Excel anual con los importes: el Consolidado 2 debe ser la planilla que se rellena.";

    /// <summary>S154: la hoja de la BASE no trae ningún importe que la Fase 2 pueda usar.</summary>
    internal static string BaseWithoutAmounts(string fileName, string sheetName) =>
        $"La hoja «{sheetName}» de «{fileName}» no trae ningún importe en la columna {InputSheetRoles.QuotaHeader}: el Consolidado 1 debe ser el Excel anual con los importes.";

    /// <summary>S154: no se pudo comprobar la hoja del Consolidado 1; se avisa sin bloquear.</summary>
    internal static string UnverifiedBase(string fileName, string sheetName) =>
        $"No se pudo comprobar qué archivo es el Consolidado 1 (archivo «{fileName}», hoja «{sheetName}»): no se pudo leer la hoja o no trae las columnas esperadas.";

    /// <summary>S154: no se pudo comprobar la hoja del Consolidado 2; se avisa sin bloquear.</summary>
    internal static string UnverifiedPlanilla(string fileName, string sheetName) =>
        $"No se pudo comprobar qué archivo es el Consolidado 2 (archivo «{fileName}», hoja «{sheetName}»): no se pudo leer la hoja o no trae las columnas esperadas.";

    /// <summary>S154: leyenda de Ejecución con los papeles invertidos, y dónde se corrige.</summary>
    internal static string SwappedRoutesLegend(string baseFile, string baseSheet, string planillaFile, string planillaSheet) =>
        $"{Swapped} El Consolidado 1 (archivo «{baseFile}», hoja «{baseSheet}») es la planilla que se rellena y el " +
        $"Consolidado 2 (archivo «{planillaFile}», hoja «{planillaSheet}») es el Excel anual con los importes. " +
        "Corrígelo en Configuración → Insumos.";

    /// <summary>S154: leyenda de Ejecución cuando el Consolidado 1 tiene la planilla.</summary>
    internal static string PlanillaInBaseSlotLegend(string fileName, string sheetName) =>
        $"En el Consolidado 1 (archivo «{fileName}», hoja «{sheetName}») está la planilla que se rellena: ahí debe ir " +
        $"el Excel anual con los importes en la columna {InputSheetRoles.QuotaHeader}. " +
        "Corrige la ruta y la hoja en Configuración → Insumos.";

    /// <summary>S154: leyenda de Ejecución cuando el Consolidado 2 tiene el Excel anual con los importes.</summary>
    internal static string BaseInPlanillaSlotLegend(string fileName, string sheetName) =>
        $"En el Consolidado 2 (archivo «{fileName}», hoja «{sheetName}») está el Excel anual con los importes: ahí " +
        $"debe ir la planilla que se rellena (columnas {InputSheetRoles.PlanillaColumnsText}). " +
        "Corrige la ruta y la hoja en Configuración → Insumos.";

    /// <summary>S154: leyenda de Ejecución cuando la hoja del Consolidado 2 no se pudo leer; no bloquea el play.</summary>
    internal static string PlanillaUnverifiedLegend(string fileName, string sheetName) =>
        $"No se pudo comprobar qué hoja es el Consolidado 2 (archivo «{fileName}», hoja «{sheetName}»): " +
        "revise la ruta y la hoja en Configuración → Insumos.";
}
