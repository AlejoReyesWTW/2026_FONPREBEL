using FonPrebel.Application.Interfaces;
using Wpf.Ui.Controls;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// Textos que la pantalla Ejecución muestra en su estado vacío, en el aviso del progreso general pendiente,
/// en los tooltips de las tres acciones y en el resultado de la validación de recuperación.
/// </summary>
/// <remarks>
/// Se centralizan acá para que la vista no componga mensajes y para que el ViewModel quede enfocado en el
/// estado. Ninguno de estos textos afirma datos de negocio: describen el estado de la pantalla o el motivo
/// por el que una acción está bloqueada o pendiente.
/// </remarks>
internal static class ExecutionNotices
{
    /// <summary>Estado vacío: no hay lote del que leer nada.</summary>
    internal const string EmptyStateTitle = "Todavía no hay ningún lote en curso.";

    /// <summary>Qué va a aparecer en la pantalla cuando exista un lote.</summary>
    internal const string EmptyStateDetail =
        "Cuando inicies el proceso vas a ver el lote activo, el avance de las cinco fases con sus cifras reales y el resultado de cada una.";

    /// <summary>Tooltip de INICIAR mientras el proceso de las fases 1 y 2 está corriendo.</summary>
    internal const string StartRunning =
        "El proceso está corriendo. Espera a que terminen la lectura y el completado.";

    /// <summary>
    /// Aviso cuando la pantalla no tiene con qué leer ni escribir: sin las piezas de trabajo no se inventa
    /// nada y se le pide al analista reintentar, sin nombrar mecanismos internos.
    /// </summary>
    internal const string RunUnavailable =
        "No se pudo iniciar el proceso. Cierra y abre la aplicación y vuelve a intentarlo.";

    /// <summary>Sin ruta o sin hoja configurada no hay nada que leer: se manda a Configuración.</summary>
    internal const string RunSettingsMissing =
        "Falta la ruta o la hoja de la BASE o de la PLANILLA. Cárgalas en Configuración y guarda antes de iniciar.";

    /// <summary>
    /// A77: cuando el lote de la corrida no se pudo guardar, la fase 1 lo dice con el motivo. Sin lote no hay
    /// dónde dejar las horas, así que no se escribe nada en la PLANILLA.
    /// </summary>
    internal static string BatchNotRecordedDetail(string reason) =>
        $"No se pudo registrar el lote de esta corrida: {reason.Trim()} No se escribió nada.";

    /// <summary>Resultado general cuando la corrida se detuvo porque su lote no quedó guardado.</summary>
    internal const string BatchNotRecordedOutcome =
        "La corrida se detuvo y no se escribió nada: no se pudo dejar registrado el lote en la base local. " +
        "Revisa el apartado de Logs y vuelve a intentarlo.";

    /// <summary>Fase 2 cuando el libro de la PLANILLA no tiene una columna obligatoria.</summary>
    internal const string MissingColumnsDetail =
        "Faltan columnas obligatorias en la PLANILLA: no se escribió nada.";

    /// <summary>Resultado general cuando el plan quedó bloqueado por columnas faltantes.</summary>
    internal const string MissingColumnsOutcome =
        "No se escribió nada. Faltan columnas obligatorias en la PLANILLA; el detalle de cuáles quedó en el apartado de Logs.";

    /// <summary>
    /// Fase 2 cuando ningún grupo de la PLANILLA se pudo completar: no se escribe nada y el motivo queda en la
    /// bitácora de incongruencias (S55 y §2.29 regla 6).
    /// </summary>
    internal static string NothingCompletedDetail(int untouched) =>
        $"No se escribió nada: {Plural(untouched, "grupo", "grupos")} sin completar. " +
        "El motivo de cada uno quedó en el apartado de Logs.";

    /// <summary>Resultado general cuando ningún grupo se pudo completar.</summary>
    internal static string NothingCompletedOutcome(int untouched) =>
        $"No se escribió nada: {Plural(untouched, "grupo", "grupos")} sin completar. Revise el apartado de Logs para ver el motivo.";

    /// <summary>
    /// Resultado general cuando los grupos sanos se escribieron y otros quedaron sin tocar (S55): «La PLANILLA
    /// quedó completa en 114 de 117 grupos. 3 grupos no se tocaron: revise el apartado de Logs.»
    /// </summary>
    internal static string PartiallyCompletedOutcome(PlanillaFillPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        int untouched = plan.UntouchedGroups.Count;
        string verb = untouched == 1 ? "se tocó" : "se tocaron";

        return $"La PLANILLA quedó completa en {ExecutionLabels.Count(plan.CompletedGroups)} de " +
               $"{ExecutionLabels.Count(plan.Groups)} grupos. {Plural(untouched, "grupo", "grupos")} no {verb}: " +
               "revise el apartado de Logs.";
    }

    /// <summary>
    /// Línea de la confirmación previa con los grupos que se completan y los que quedan sin tocar (S55). Queda
    /// vacía cuando el plan no informa grupos, para no inventar cifras.
    /// </summary>
    internal static string ConfirmationGroups(PlanillaFillPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.Groups == 0)
        {
            return string.Empty;
        }

        string line =
            $"Grupos que se completan: {ExecutionLabels.Count(plan.CompletedGroups)} de {ExecutionLabels.Count(plan.Groups)}.\n";

        return plan.UntouchedGroups.Count == 0
            ? line
            : line + $"Grupos que quedan sin tocar: {ExecutionLabels.Count(plan.UntouchedGroups.Count)}.\n";
    }

    /// <summary>Fase 2 cuando la PLANILLA ya tiene todo lo que la BASE aporta.</summary>
    internal const string NothingToCompleteDetail =
        "No había nada que completar: la PLANILLA ya tiene los valores de la BASE.";

    /// <summary>Resultado general cuando no había trabajo por hacer.</summary>
    internal const string NothingToCompleteOutcome =
        "No se escribió nada: la PLANILLA ya estaba completa.";

    /// <summary>Fase 2 cuando el analista no confirma la escritura.</summary>
    internal const string WriteDeclinedDetail = "No se confirmó la escritura: no se escribió nada.";

    /// <summary>Resultado general cuando el analista no confirma: no se toca el archivo.</summary>
    internal const string WriteDeclinedOutcome = "No se escribió nada: no se confirmó la escritura.";

    /// <summary>
    /// Resultado general después de escribir: el archivo se sobrescribió en su lugar, con respaldo previo y
    /// verificación posterior.
    /// </summary>
    internal const string RunCompletedOutcome =
        "Listo: la PLANILLA quedó completa. El archivo se guardó en su lugar y antes se guardó una copia de respaldo verificada.";

    /// <summary>
    /// Resultado general cuando el proceso se detuvo por algo que no se esperaba: no se afirma que el archivo
    /// quedó intacto, porque eso no se comprobó.
    /// </summary>
    internal static string RunUnexpected(string reason) =>
        $"El proceso se detuvo: {reason}. Revisa la PLANILLA antes de volver a intentarlo.";

    /// <summary>
    /// S59: alerta de la pantalla Ejecución cuando la corrida dejó celdas sin completar. Son dos párrafos —qué
    /// pasó y qué sí quedó completo, y dónde está el detalle— sin tecnicismos y en español neutro. El texto es
    /// el acordado y no se reescribe en la vista.
    /// </summary>
    internal const string IncompleteCellsAlert =
        "Una o varias celdas no se pudieron completar ni calcular porque hay incongruencias entre la BASE y la " +
        "PLANILLA. El resto del archivo se completó correctamente.\n\n" +
        "Revise el apartado de Logs: allí encontrará el detalle de cuáles filas no se pudieron llenar, para " +
        "tomar acción.";

    /// <summary>
    /// Conteo de la alerta: «3 grupos sin completar de 117.» y «1 grupo sin completar de 117.» cuando queda uno
    /// solo, para no leer nunca «1 grupos».
    /// </summary>
    internal static string IncompleteCellsCount(int untouched, int groups) =>
        (untouched == 1 ? "1 grupo" : $"{ExecutionLabels.Count(untouched)} grupos") +
        $" sin completar de {ExecutionLabels.Count(groups)}.";

    /// <summary>§2.27: el botón de la pantalla dice exactamente esto; «abortar» no se usa.</summary>
    internal const string CancelActionLabel = ExecutionViewModel.CancelAndUndoLabel;

    /// <summary>Título del modal que confirma «Cancelar y deshacer» (§2.27 regla 1).</summary>
    internal const string CancelConfirmationTitle = ExecutionViewModel.CancelConfirmationTitle;

    /// <summary>
    /// Aviso al pedir la cancelación: el botón ya no se vuelve a pulsar, la corrida se detiene en el próximo
    /// punto de control (§2.27 regla 5).
    /// </summary>
    internal const string CancelRequestedNotice =
        "Pediste cancelar: la corrida se detendrá al terminar el paso actual, sin interrumpir la escritura del archivo.";

    /// <summary>Motivo con el que se cierra la fase que estaba en curso (§2.27 regla 4).</summary>
    internal const string CancelReason =
        "El analista canceló la corrida: la fase quedó cerrada sin terminar y el lote se descarta.";

    /// <summary>Resultado de la corrida cancelada con su lote a la vista (§2.27 reglas 2, 3, 7 y 8).</summary>
    internal static string CancelOutcome(string batchCode) =>
        (string.IsNullOrWhiteSpace(batchCode)
            ? "Cancelaste la ejecución: el lote"
            : $"Cancelaste la ejecución: el lote {batchCode}") +
        " quedó cancelado por el analista y se descarta: no se reanuda y no se le envían correos. " +
        "La PLANILLA volvió a como estaba y los PDFs ya generados quedaron en la carpeta de descartados. " +
        "Ya puedes iniciar una ejecución nueva.";

    /// <summary>Resultado de la corrida cancelada antes de que su lote quedara registrado.</summary>
    internal const string CancelWithoutBatchOutcome =
        "Cancelaste la corrida antes de que su lote quedara registrado: no se escribió nada y ya puedes iniciar una corrida nueva.";

    /// <summary>
    /// §2.28 regla 14: la corrida terminó bien pero el lote no se pudo cerrar como completado. La pantalla no afirma
    /// que quedó cerrado y dice el motivo.
    /// </summary>
    internal static string BatchCloseNotRecorded(string batchCode, string? reason) =>
        $"La corrida terminó, pero no se pudo cerrar el lote {batchCode} como completado: " +
        $"{(string.IsNullOrWhiteSpace(reason) ? "la base local no respondió" : reason.Trim())} Revisa el apartado de Logs.";

    /// <summary>
    /// La cancelación se atendió pero el lote no se pudo guardar con su estado: la pantalla no afirma que quedó
    /// descartado y dice el motivo.
    /// </summary>
    internal static string CancelNotRecorded(string batchCode, string reason) =>
        $"Cancelaste la corrida, pero no se pudo dejar el lote {batchCode} como cancelado por el analista: " +
        $"{reason.Trim()} Revisa el apartado de Logs.";

    /// <summary>§2.28 r1: leyenda de una línea del play cuando autoriza la corrida (fases 1 a 3).</summary>
    internal const string StartActionLegend = "Iniciar proceso";

    /// <summary>S134 (spec 0.47): leyenda y nombre accesible del play azul cuando la corrida terminó.</summary>
    internal const string NewRunActionLegend = "Nueva ejecución";

    /// <summary>S134: qué hace el play azul al pulsarlo: vuelve a validar la PLANILLA para otro lote.</summary>
    internal const string NewRunToolTip =
        "Nueva ejecución: vuelve a comprobar la PLANILLA para habilitar el inicio de otro lote.";

    /// <summary>§2.28 r2: leyenda de una línea del play cuando autoriza la fase 4.</summary>
    internal const string SendEmailsActionLegend = "Enviar correos";

    /// <summary>§2.28 r2 (S86): leyenda de una línea del play cuando hay correos FALLIDO reintentables.</summary>
    internal const string RetryFailedActionLegend = "Reintentar envíos fallidos";

    /// <summary>
    /// S114 (§2.30 r24): leyenda del play cuando el reintento incluye inciertos. Nombra cuántos hay de cada clase
    /// y avisa que esos correos pudieron salir y podrían llegar duplicados. Sin modal: el reintento arranca igual.
    /// </summary>
    internal static string RetryWithUncertainLegend(int failed, int uncertain) =>
        $"Reintentar envíos fallidos: {Plural(failed, "fallido", "fallidos")} y " +
        $"{Plural(uncertain, "incierto", "inciertos")}. " +
        "Los inciertos pudieron salir y podrían llegar duplicados si se reenvían.";

    /// <summary>S116: leyenda bajo el play cuando tras el segundo intento quedan correos sin enviar.</summary>
    internal const string SecondAttemptLegend =
        "Hay correos que después del segundo intento siguen sin poder enviarse. ¿Qué deseas hacer: terminar hasta " +
        "aquí conservando los cambios, o cancelar?";

    /// <summary>Leyenda de una línea del play mientras el proceso corre: el mismo botón pide la pausa.</summary>
    internal const string PauseActionLegend = "Pausar el proceso";

    /// <summary>Tooltip de INICIAR cuando ya hay un lote en ejecución.</summary>
    internal const string StartBlockedByRunning =
        "Ya hay un lote en ejecución: no se inicia otro hasta que termine o se cancele.";

    /// <summary>Tooltip de INICIAR cuando el gate del Anexo D está abierto.</summary>
    internal const string StartReady =
        "Lee la BASE y la PLANILLA y completa la PLANILLA DE COBROS. Antes de escribir te pide confirmación.";

    /// <summary>Fase 1 con lo que se leyó de cada libro, en palabras del analista (S51).</summary>
    internal static string ReadDone(WorkbookSheet source, WorkbookSheet target) =>
        $"De la BASE leí la hoja «{source.SheetName}»: {RunTrace.Rows(source.Count)}. " +
        $"De la PLANILLA leí la hoja «{target.SheetName}»: {RunTrace.Rows(target.Count)}.";

    /// <summary>Fase 1 cuando un libro no se puede abrir o no tiene la hoja configurada.</summary>
    internal static string ReadFailed(string reason) => $"No se pudo leer el libro: {reason}.";

    /// <summary>
    /// §3 fase 1 paso 4: la PLANILLA está abierta en otro programa, así que la fase se detiene con el nombre
    /// del archivo y con lo que el analista tiene que hacer.
    /// </summary>
    internal static string DestinationLockedDetail(string fileName) =>
        $"La PLANILLA está abierta en otro programa: cierra {fileName} y vuelve a presionar play. No se escribió nada.";

    /// <summary>Resultado general cuando la PLANILLA está tomada: no se escribió nada y se pide reintentar.</summary>
    internal static string DestinationLockedOutcome(string fileName) =>
        $"No se escribió nada: la PLANILLA {fileName} está abierta en otro programa. " +
        "Ciérrala y vuelve a presionar play para reintentar.";

    /// <summary>Resultado general cuando la lectura se detuvo: no se escribe nada.</summary>
    internal static string ReadFailedOutcome(string reason) =>
        $"No se pudo leer la BASE o la PLANILLA: {reason}. No se escribió nada.";

    /// <summary>
    /// Fase 2 cuando el escritor rechazó la PLANILLA —la verificación posterior no coincidió o el respaldo no se
    /// pudo crear—: nombra el archivo y deja claro que no se escribió (A79).
    /// </summary>
    internal static string WriteRefusedDetail(string fileName) =>
        $"No se escribió en {fileName}: la escritura se rechazó. El aviso explica el motivo.";

    /// <summary>
    /// A79 y §2.17: cuando la escritura se rechaza, el aviso que ve el analista nombra el archivo, dice el motivo
    /// que informó la verificación y afirma que el original quedó intacto. Antes de A79 este rechazo llegaba
    /// como excepción sin controlar al depurador.
    /// </summary>
    internal static string WriteRefusedNotice(string fileName, string reason) =>
        $"No se pudo completar la PLANILLA {fileName}. {Sentence(reason)} " +
        "El archivo original quedó intacto: no se reemplazó.";

    /// <summary>El motivo como una frase cerrada, para que el aviso no termine en dos puntos ni sin punto.</summary>
    private static string Sentence(string reason)
    {
        string text = reason.Trim();

        if (text.Length == 0)
        {
            return string.Empty;
        }

        return text.EndsWith('.') ? text : text + ".";
    }

    /// <summary>
    /// Fase 2 con el resumen de lo que quedó escrito en la PLANILLA, la línea de la verificación posterior y el
    /// nombre del respaldo. Si la escritura no informó verificación ni respaldo, no se inventa ninguno.
    /// </summary>
    internal static string Written(WorkbookWriteResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        string written =
            $"Escribe la PLANILLA: {Plural(result.Applied, "celda", "celdas")}, " +
            $"{Plural(result.Formulae, "total", "totales")} y {Plural(result.Merged, "combinación", "combinaciones")}.";

        if (result.SkippedMerges.Count > 0)
        {
            written +=
                $" {Plural(result.SkippedMerges.Count, "combinación", "combinaciones")} ya estaban hechas y no se tocaron.";
        }

        if (result.Verification is { Succeeded: true } verification)
        {
            written += " " + verification.Summary;
        }

        if (result.Backup is { } backup)
        {
            written += $" Respaldo verificado: {backup.FileName}.";
        }

        return written;
    }

    /// <summary>Cantidad con su palabra en singular o plural, para no leer "1 filas".</summary>
    private static string Plural(int count, string singular, string plural) =>
        $"{ExecutionLabels.Count(count)} {(count == 1 ? singular : plural)}";

    /// <summary>Tooltip de REANUDAR cuando hay un lote interrumpido.</summary>
    internal const string ResumeExplanation =
        "Valida las entradas del lote interrumpido y deja el lote listo para reanudar. La continuación del proceso llega con el bloque B.";

    /// <summary>
    /// A98: tooltip del botón cuando el analista detuvo la corrida en un punto de control. La continuación no está
    /// implementada, así que dice lo que el botón sí hace: empezar una corrida nueva.
    /// </summary>
    internal const string PausedExplanation =
        "Te detuviste en un punto de control. La continuación del proceso llega con el bloque B: al pulsar empieza una corrida nueva.";

    /// <summary>Tooltip de REANUDAR cuando no hay nada que reanudar.</summary>
    internal const string ResumeUnavailable = "No hay ningún lote interrumpido que se pueda reanudar.";

    /// <summary>Tooltip de CANCELAR cuando la ejecución está en curso.</summary>
    internal const string CancelExplanation =
        "Detiene la ejecución al terminar el paso actual y descarta el lote: no se reanuda y no se le envían correos. " +
        "La escritura del archivo no se interrumpe.";

    /// <summary>Tooltip de CANCELAR cuando no hay ninguna ejecución en curso.</summary>
    internal const string CancelUnavailable = "No hay ninguna ejecución en curso para cancelar.";

    /// <summary>
    /// Traduce el resultado de <see cref="IBatchResumeService.ValidateAsync"/> a un aviso con su tono. Leer
    /// "pausado por inconsistencia" como un éxito sería afirmar algo que no pasó (Anexo F.5).
    /// </summary>
    internal static (string Text, InfoBarSeverity Severity) ResumeOutcome(BatchResumeValidationResult validation)
    {
        string batch = string.IsNullOrWhiteSpace(validation.BatchCode)
            ? "El lote"
            : $"El lote {validation.BatchCode}";

        if (validation.CanResume)
        {
            return (
                $"{batch} quedó listo para reanudar: las huellas de las entradas de la ejecución coinciden. La continuación del proceso llega con el bloque B.",
                InfoBarSeverity.Success);
        }

        if (validation.Outcome == BatchOutcome.PausedByInconsistency)
        {
            string reason = string.IsNullOrWhiteSpace(validation.Reason)
                ? "una entrada cambió respecto de la huella registrada"
                : validation.Reason;

            return (
                $"{batch} quedó pausado por inconsistencia: {reason}. Revisa las entradas antes de volver a intentarlo.",
                InfoBarSeverity.Warning);
        }

        string detail = string.IsNullOrWhiteSpace(validation.Reason)
            ? "no hay ninguna ejecución interrumpida para validar"
            : validation.Reason;

        return ($"No se pudo dejar el lote listo para reanudar: {detail}.", InfoBarSeverity.Error);
    }

    /// <summary>S152: leyenda amarilla cuando la BASE y la PLANILLA apuntan al mismo archivo y la misma hoja.</summary>
    internal const string CrossedInputRoutes =
        "Las rutas de los insumos están cruzadas: el Consolidado 1 (la BASE) y el Consolidado 2 (la PLANILLA) apuntan al mismo archivo y a la misma hoja. En Configuración → Insumos, el Consolidado 1 debe ser el Excel anual con los importes y el Consolidado 2 la planilla que se rellena.";

    /// <summary>S152: leyenda cuando la hoja de la BASE no trae ningún importe numérico en CUOTA MENSUAL.</summary>
    internal static string BaseWithoutAmounts(string fileName, string sheetName) => $"La BASE (archivo «{fileName}», hoja «{sheetName}») no trae ningún importe en la columna CUOTA MENSUAL: la Fase 2 no podría completar ningún grupo. Revise la ruta y la hoja en Configuración → Insumos.";

    /// <summary>S152: leyenda cuando la BASE no se pudo leer para comprobar la columna CUOTA MENSUAL.</summary>
    internal static string BaseQuotaUnverified(string fileName, string sheetName) => $"No se pudo comprobar que la BASE (archivo «{fileName}», hoja «{sheetName}») traiga importes en la columna CUOTA MENSUAL. Revise la ruta y la hoja en Configuración → Insumos.";
}
