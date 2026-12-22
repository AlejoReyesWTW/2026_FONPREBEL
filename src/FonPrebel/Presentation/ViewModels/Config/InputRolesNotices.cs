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

    /// <summary>S156: la parte que explica la consecuencia va en negrita en la leyenda de Ejecución.</summary>
    internal const string MonthsDifferBold =
        "No se ejecutará el proceso porque con meses truncados se generaría información inconsistente y falsa.";

    /// <summary>S156: leyenda de Ejecución cuando la hoja de la BASE y la de la PLANILLA son de meses distintos.</summary>
    internal static string MonthsDifferLead(string baseSheet, string planillaSheet) =>
        $"Las hojas seleccionadas no son del mismo mes: la del Consolidado 1 (la BASE) es «{baseSheet}» y la del " +
        $"Consolidado 2 (la PLANILLA) es «{planillaSheet}». ";

    /// <summary>S156: dónde se corrigen las hojas cuando los meses no coinciden.</summary>
    internal const string MonthsDifferTail =
        " Revisa las hojas seleccionadas en los Excel de insumo, en el apartado de Configuración → Insumos.";

    /// <summary>S156: leyenda completa de Ejecución cuando los meses no coinciden.</summary>
    internal static string MonthsDifferLegend(string baseSheet, string planillaSheet) =>
        MonthsDifferLead(baseSheet, planillaSheet) + MonthsDifferBold + MonthsDifferTail;

    /// <summary>S156: aviso de Configuración en los dos campos cuando las hojas son de meses distintos.</summary>
    internal static string MonthsDifferField(
        string baseFile,
        string baseSheet,
        string planillaFile,
        string planillaSheet) =>
        $"Las hojas seleccionadas no son del mismo mes: la del Consolidado 1 (la BASE, archivo «{baseFile}») es " +
        $"«{baseSheet}» y la del Consolidado 2 (la PLANILLA, archivo «{planillaFile}») es «{planillaSheet}». " +
        MonthsDifferBold +
        " Revisa las hojas seleccionadas en los Excel de insumo en Configuración.";

    /// <summary>S156: leyenda de Ejecución cuando un nombre de hoja no dice el mes; no bloquea el play.</summary>
    internal static string MonthsUnverifiedLegend(
        string baseFile,
        string baseSheet,
        string planillaFile,
        string planillaSheet) =>
        "No se pudo comprobar que las hojas de la BASE y de la PLANILLA sean del mismo mes " +
        $"(archivo «{baseFile}», hoja «{baseSheet}»; archivo «{planillaFile}», hoja «{planillaSheet}»): " +
        "el nombre de una hoja no dice el mes. Revise las hojas seleccionadas en Configuración → Insumos.";

    /// <summary>S156: aviso de Configuración cuando un nombre de hoja no dice el mes; no bloquea el guardado.</summary>
    internal static string MonthsUnverifiedNote(
        string baseFile,
        string baseSheet,
        string planillaFile,
        string planillaSheet) =>
        "No se pudo comprobar que las hojas del Consolidado 1 y del Consolidado 2 sean del mismo mes " +
        $"(archivo «{baseFile}», hoja «{baseSheet}»; archivo «{planillaFile}», hoja «{planillaSheet}»): " +
        "el nombre de una hoja no dice el mes.";
}
