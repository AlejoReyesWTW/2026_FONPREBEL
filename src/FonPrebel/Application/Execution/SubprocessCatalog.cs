namespace FonPrebel.Application.Execution;

/// <summary>
/// S64: el catálogo de los 25 subprocesos, en orden de fase y, dentro de cada fase, en orden de ejecución.
/// Es la única fuente de verdad de cuántas partes tiene el anillo de cada fase: nadie más lleva esa cuenta.
/// </summary>
/// <remarks>
/// El orden de <see cref="All"/> es el de las filas de la fase en el §3 del spec: 5, 8, 5, 4 y 3 subprocesos.
/// <see cref="ForPhase"/> devuelve la misma lista sin copiarla, así que las dos lecturas coinciden siempre.
/// </remarks>
public static class SubprocessCatalog
{
    /// <summary>Los 25 subprocesos, en orden de fase y de ejecución.</summary>
    public static IReadOnlyList<PhaseSubprocessInfo> All { get; } =
    [
        new(PhaseSubprocess.Phase1ReadsBase, 1, "Revisa la BASE"),
        new(PhaseSubprocess.Phase1ReadsPlanilla, 1, "Revisa la PLANILLA"),
        new(PhaseSubprocess.Phase1CountsRows, 1, "Cuenta las filas de cada hoja"),
        new(PhaseSubprocess.Phase1ChecksDestinationNotLocked, 1, "Comprueba que el Consolidado 2 no esté abierto"),
        new(PhaseSubprocess.Phase1RecordsBatch, 1, "Deja registrado el lote y las horas"),

        new(PhaseSubprocess.Phase2BuildsIndex, 2, "Cruza los dos archivos y arma el llenado"),
        new(PhaseSubprocess.Phase2SetsAsideInconsistencies, 2, "Aparta los grupos con incongruencia"),
        new(PhaseSubprocess.Phase2ConfirmsWrite, 2, "Pide confirmación antes de escribir"),
        new(PhaseSubprocess.Phase2BacksUpWorkbook, 2, "Guarda un respaldo del libro"),
        new(PhaseSubprocess.Phase2WritesValues, 2, "Escribe cuotas, totales y combinaciones"),
        new(PhaseSubprocess.Phase2VerifiesWrite, 2, "Comprueba lo que quedó escrito"),
        new(PhaseSubprocess.Phase2ReplacesWorkbook, 2, "Reemplaza el archivo en un solo paso"),
        new(PhaseSubprocess.Phase2RecordsBatch, 2, "Deja registrado el lote y las horas"),

        new(PhaseSubprocess.Phase3ChecksOutputFolder, 3, "Comprueba la carpeta de salida"),
        new(PhaseSubprocess.Phase3GeneratesPdfs, 3, "Genera un PDF por jubilado"),
        new(PhaseSubprocess.Phase3ProtectsPdfs, 3, "Protege cada PDF con la cédula"),
        new(PhaseSubprocess.Phase3SavesPdfs, 3, "Guarda los PDF en la carpeta"),
        new(PhaseSubprocess.Phase3RecordsRecipients, 3, "Deja registrado el resultado de cada jubilado"),

        new(PhaseSubprocess.Phase4PreparesMailingList, 4, "Prepara la lista de correos disponibles"),
        new(PhaseSubprocess.Phase4SendsEmails, 4, "Envía los correos, uno por uno"),
        new(PhaseSubprocess.Phase4RecordsDeliveries, 4, "Deja registrado el estado de cada envío"),
        new(PhaseSubprocess.Phase4SkipsConfirmedOnResume, 4, "Al reanudar no reenvía lo confirmado"),

        new(PhaseSubprocess.Phase5BuildsReportTables, 5, "Arma las dos tablas del informe"),
        new(PhaseSubprocess.Phase5WritesReport, 5, "Escribe el Excel del informe"),
        new(PhaseSubprocess.Phase5ClosesBatch, 5, "Cierra el lote"),
    ];

    private static readonly Dictionary<int, PhaseSubprocessInfo[]> ByPhase =
        All.GroupBy(step => step.Phase).ToDictionary(group => group.Key, group => group.ToArray());

    /// <summary>Cantidad total de subprocesos de una corrida: 25.</summary>
    public static int Total => All.Count;

    /// <summary>Los subprocesos de una fase, en orden de ejecución.</summary>
    /// <exception cref="ArgumentOutOfRangeException">La fase no es una de las cinco del proceso.</exception>
    public static IReadOnlyList<PhaseSubprocessInfo> ForPhase(int phase) =>
        ByPhase.TryGetValue(phase, out PhaseSubprocessInfo[]? steps)
            ? steps
            : throw new ArgumentOutOfRangeException(nameof(phase), phase, "La fase va de 1 a 5.");

    /// <summary>Cuántas partes tiene el anillo de esa fase.</summary>
    public static int CountForPhase(int phase) => ForPhase(phase).Count;
}
