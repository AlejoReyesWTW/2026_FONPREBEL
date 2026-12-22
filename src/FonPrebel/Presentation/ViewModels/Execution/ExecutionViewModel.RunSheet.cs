using System.IO;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.Logging;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;
using Wpf.Ui.Controls;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Fase 2 desde la pantalla Ejecución (S51 y S55): arma el plan con la BASE y la PLANILLA leídas, deja el
/// recorrido en la bitácora, pide confirmación y escribe. Vive aparte de <c>ExecutionViewModel.Run.cs</c> para
/// que el archivo del flujo quede corto y se lea de arriba abajo, como pide S2.
/// </summary>
/// <remarks>
/// Los puntos de control de la pausa y de la cancelación (§2.26 y §2.27) están en esta fase y en ninguno dentro
/// de la escritura del libro: la cancelación se atiende antes de escribir o después del reemplazo, nunca a
/// medio reemplazar el archivo.
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>
    /// Fase 2: arma el plan con la BASE y la PLANILLA leídas, deja el recorrido en la bitácora y decide. Con
    /// columnas faltantes informa y no escribe; sin trabajo tampoco —y si eso pasa porque ningún grupo se pudo completar,
    /// lo dice—; con trabajo, la escritura no arranca sin la confirmación del analista. Un grupo con
    /// incongruencia se quedó fuera del plan y no se toca (S55).
    /// </summary>
    private async Task<bool> CompleteSheetAsync(
        RunTools tools,
        RunSettings settings,
        WorkbookSheet source,
        WorkbookSheet target)
    {
        CompletePhase.Begin();
        EnterPhase(2);

        PhaseProgress completing = RunProgress.For(2);
        PlanillaFillPlan plan = tools.Calculator.Build(source, target);

        // El cálculo cruza los dos archivos y aparta los grupos incongruentes en la misma pasada (S55): las
        // dos partes del anillo quedan cerradas juntas, en el orden en que el cálculo las hizo.
        completing.MarkClosed(PhaseSubprocess.Phase2BuildsIndex);
        completing.MarkClosed(PhaseSubprocess.Phase2SetsAsideInconsistencies);

        // A77 (F2-9): la fase 2 arranca su fila con los grupos que va a recorrer y la cierra con lo que hizo.
        await RecordPhaseStartedAsync(2, plan.Groups).ConfigureAwait(true);

        // §2.29 regla 2: el cruce y los grupos quedan en la bitácora, no en una caja de la pantalla.
        LogStep(RunTrace.Crossed(plan));

        // S57: las incongruencias de datos van a su propia bitácora y quedan como avisos en ejecucion.log.
        LogInconsistencies(target, plan);

        // §2.27 regla 5: entre el cálculo y la escritura es un punto de control; la cancelación no entra en
        // la escritura del libro.
        if (await StopsForCancelAsync(2, 0, plan.Groups).ConfigureAwait(true))
        {
            return false;
        }

        if (plan.BlockingIssues.Count > 0)
        {
            CompletePhase.Fail(ExecutionNotices.MissingColumnsDetail);
            ShowRunResult(ExecutionNotices.MissingColumnsOutcome);
            await RecordPhaseFailedAsync(2, "COLUMNAS", ExecutionNotices.MissingColumnsDetail, plan.Groups)
                .ConfigureAwait(true);
            Log.Warning("Proceso desde Ejecución: faltan columnas — {Motivos}", string.Join(" | ", plan.BlockingIssues));

            return false;
        }

        if (!plan.HasWork)
        {
            if (plan.UntouchedGroups.Count > 0)
            {
                int untouched = plan.UntouchedGroups.Count;
                string detail = ExecutionNotices.NothingCompletedDetail(untouched);

                CompletePhase.Fail(detail);
                ShowRunResult(ExecutionNotices.NothingCompletedOutcome(untouched));
                await RecordPhaseFailedAsync(2, "SIN_COMPLETAR", detail, plan.Groups).ConfigureAwait(true);
                Log.Warning(
                    "Proceso desde Ejecución: ningún grupo se pudo completar — {Grupos} grupo(s) sin tocar",
                    untouched);

                return false;
            }

            CompletePhase.Complete(ExecutionNotices.NothingToCompleteDetail);
            ShowRunResult(ExecutionNotices.NothingToCompleteOutcome);
            if (await RecordPhaseCompletedAsync(2, 0, plan.Groups).ConfigureAwait(true))
            {
                completing.MarkClosed(PhaseSubprocess.Phase2RecordsBatch);
            }
            Log.Information("Proceso desde Ejecución: no hay nada que completar");

            return false;
        }

        // S143: la carpeta del respaldo es la del lote de esta ejecución —la misma de sus PDFs y de su informe—.
        // Sin carpeta de salida configurada se conserva el lugar de siempre, junto a la PLANILLA.
        string? outputFolder = await ReadSettingAsync(AppConfigurationKeys.OutputFolder).ConfigureAwait(true);
        string backupFolder = BatchFolderResolver.BackupFolder(
            outputFolder,
            _batch?.Code,
            _batch?.CreatedAtUtc.ToLocalTime(),
            settings.PlanillaPath,
            settings.Period.Year,
            settings.Period.MonthNumber);
        string backupDestination = BatchFolderResolver.UsesBatchFolder(
            outputFolder,
            _batch?.Code,
            _batch?.CreatedAtUtc.ToLocalTime())
            ? $"la carpeta del lote {backupFolder}"
            : $"la carpeta {BatchFolderResolver.LegacyBackupFolderName}\\{settings.Period.Year:0000}\\{settings.Period.MonthNumber:00}";

        if (!ConfirmWrite(tools.ConfirmationDialog, settings.PlanillaPath, plan, backupDestination))
        {
            // Decir «no» a la escritura no completa la fase: la deja cancelada. Marcarla completada pintaba el
            // anillo al 100 % y todos los subprocesos llenos, sobre un archivo que no se tocó.
            CompletePhase.Cancel(ExecutionNotices.WriteDeclinedDetail);
            ShowRunResult(ExecutionNotices.WriteDeclinedOutcome);
            await RecordPhaseCancelledAsync(
                2,
                "ESCRITURA_NO_CONFIRMADA",
                ExecutionNotices.WriteDeclinedDetail,
                0,
                plan.Groups).ConfigureAwait(true);
            Log.Information("Proceso desde Ejecución: la escritura no se confirmó");

            return false;
        }

        completing.MarkClosed(PhaseSubprocess.Phase2ConfirmsWrite);

        // §2.27 regla 5: si el analista confirmó la cancelación mientras el modal estaba abierto, se atiende
        // acá y la escritura no empieza. Nunca se interrumpe un libro a medio reemplazar.
        if (await StopsForCancelAsync(2, 0, plan.Groups).ConfigureAwait(true))
        {
            return false;
        }

        WorkbookWriteResult result;

        try
        {
            result = await Task
                .Run(() => tools.Writer.Apply(
                    settings.PlanillaPath,
                    target,
                    plan,
                    backupFolder))
                .ConfigureAwait(true);
        }
        catch (WorkbookWriteException error)
        {
            // A79 y §2.17: el rechazo del escritor —la verificación posterior no coincidió o el respaldo no se
            // pudo crear— llega como alerta con el archivo y el motivo, y queda en errores.log. Nada de
            // excepciones sin controlar y nada de afirmar que se escribió.
            string fileName = Path.GetFileName(settings.PlanillaPath);
            string notice = ExecutionNotices.WriteRefusedNotice(fileName, error.Message);

            CompletePhase.Fail(ExecutionNotices.WriteRefusedDetail(fileName));
            ShowRunResult(notice);
            ShowNotice((notice, InfoBarSeverity.Error));
            await RecordPhaseFailedAsync(2, "ESCRITURA_RECHAZADA", error.Message, plan.Groups).ConfigureAwait(true);

            // §2.29 regla 5: la excepción de verdad va a errores.log con su tipo, su mensaje y dónde ocurrió.
            Log.Error(
                error,
                "Proceso desde Ejecución: la escritura de la PLANILLA se rechazó — {Motivo}",
                error.Message);

            return false;
        }

        // El respaldo verificado, la escritura, la verificación posterior y el reemplazo en un solo paso
        // ocurren dentro de Apply y en ese orden: el escritor lanza si alguno falla, así que llegar hasta acá
        // es la prueba de que las cuatro partes se cerraron (S62, A31, A32).
        completing.MarkClosed(PhaseSubprocess.Phase2BacksUpWorkbook);
        completing.MarkClosed(PhaseSubprocess.Phase2WritesValues);
        completing.MarkClosed(PhaseSubprocess.Phase2VerifiesWrite);
        completing.MarkClosed(PhaseSubprocess.Phase2ReplacesWorkbook);

        // §2.28 regla 10: la corrida guarda la ruta del respaldo que usó. Sin ese dato, cancelar no podría devolver
        // la PLANILLA a su lugar sin adivinar entre varios respaldos del mismo nombre. Se guarda antes del punto de
        // control de la cancelación, así una cancelación pedida durante la escritura también puede restaurar.
        await RecordPlanillaRestorePointAsync(settings.PlanillaPath, result.Backup).ConfigureAwait(true);

        // §2.29 regla 3: el paso de la escritura se escribe cuando la escritura ya ocurrió y antes de cerrar la
        // fase; si no, el archivo mostraría el cierre antes del paso que lo produjo.
        LogStep(RunTrace.PlanillaWritten(Path.GetFileName(settings.PlanillaPath), result));

        // §2.27 regla 5: la escritura terminó; una cancelación pedida mientras escribía se atiende acá y la
        // fase queda cerrada como cancelada con lo que sí quedó escrito.
        if (await StopsForCancelAsync(2, plan.CompletedGroups, plan.Groups).ConfigureAwait(true))
        {
            return false;
        }

        // A95: segundo punto de control, después del reemplazo atómico; la escritura nunca lo consultó.
        bool stoppedAfterWrite = ConsumeStopRequest();

        // A77 (F2-9, §3 fase 2 paso 9): la fase 2 cierra con sus horas, sus grupos y su resultado; con la fila
        // guardada, el subproceso que deja registrado el lote se cierra y la fase llega a sus ocho partes.
        if (await RecordPhaseCompletedAsync(2, plan.CompletedGroups, plan.Groups).ConfigureAwait(true))
        {
            completing.MarkClosed(PhaseSubprocess.Phase2RecordsBatch);
        }

        // A81: la escritura quedó hecha y verificada, así que la fase 2 terminó: la ruleta deja en el centro el
        // último paso cerrado y no muestra debajo un paso que nadie está haciendo.
        completing.MarkFinished();

        CompletePhase.Complete(ExecutionNotices.Written(result));
        ShowWriteOutcome(plan, stoppedAfterWrite);

        return true;
    }
}
