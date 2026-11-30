namespace FonPrebel.Application.Execution;

/// <summary>
/// S64: los 25 subprocesos que la corrida cierra uno por uno. Cada fase tiene los suyos y todos valen lo
/// mismo dentro de su fase; la cantidad de cada fase es la cantidad de partes de su anillo (5/8/5/4/3).
/// </summary>
/// <remarks>
/// Los nombres de los miembros van en inglés y en el orden de ejecución de su fase; el rótulo que ve el
/// analista se guarda en <see cref="PhaseSubprocessInfo.Name"/> y está en español. Los dos subprocesos
/// homónimos de las fases 1 y 2 —dejar registrado el lote y las horas— llevan el prefijo de su fase.
/// </remarks>
public enum PhaseSubprocess
{
    // Fase 1 — Lectura y validación de los dos insumos.
    Phase1ReadsBase,
    Phase1ReadsPlanilla,
    Phase1CountsRows,
    Phase1ChecksDestinationNotLocked,
    Phase1RecordsBatch,

    // Fase 2 — Cruce y llenado de la PLANILLA.
    Phase2BuildsIndex,
    Phase2SetsAsideInconsistencies,
    Phase2ConfirmsWrite,
    Phase2BacksUpWorkbook,
    Phase2WritesValues,
    Phase2VerifiesWrite,
    Phase2ReplacesWorkbook,
    Phase2RecordsBatch,

    // Fase 3 — PDFs por jubilado.
    Phase3ChecksOutputFolder,
    Phase3GeneratesPdfs,
    Phase3ProtectsPdfs,
    Phase3SavesPdfs,
    Phase3RecordsRecipients,

    // Fase 4 — Envío de correos.
    Phase4PreparesMailingList,
    Phase4SendsEmails,
    Phase4RecordsDeliveries,
    Phase4SkipsConfirmedOnResume,

    // Fase 5 — Informe del lote.
    Phase5BuildsReportTables,
    Phase5WritesReport,
    Phase5ClosesBatch,
}

/// <summary>
/// Un subproceso con su fase y el rótulo en español que ve el analista: <c>PhaseSubprocessInfo(Id, Phase, Name)</c>.
/// </summary>
public sealed record PhaseSubprocessInfo(PhaseSubprocess Id, int Phase, string Name);
