using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Execution;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Domain.ValueObjects;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Lo que la pantalla Ejecución hace con el estado que lee: volcarlo en el lote activo, ofrecer la corrida
/// interrumpida y armar las cinco fases del indicador (S64).
/// </summary>
/// <remarks>
/// Va aparte de <c>ExecutionViewModel.cs</c> para que el archivo de la sección siga corto y se lea de arriba abajo,
/// como pide S2: ahí quedan la lectura y sus cancelaciones, y acá lo que se pinta con lo leído.
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>Vuelca el estado leído en la pantalla. Sin lote se limpia todo y se arman las fases vacías.</summary>
    private void Apply(ExecutionLoadResult result)
    {
        BatchStateSnapshot? batch = result.ActiveBatch;

        HasBatch = batch is not null;

        if (batch is null)
        {
            BatchCode = string.Empty;
            PeriodText = string.Empty;
            BatchStatusText = string.Empty;
            BatchStatusColor = ExecutionLabels.RunningColor;
            StartedAtText = string.Empty;
            ExecutionText = string.Empty;
            IsBatchRunning = false;
            BuildPhases(execution: null);
        }
        else
        {
            ExecutionSnapshot? last = batch.LastExecution;

            BatchCode = batch.Code;
            PeriodText = ExecutionLabels.Period(batch.PeriodYear, batch.PeriodMonth);
            BatchStatusText = ExecutionLabels.BatchStatusLabel(batch.Status);
            BatchStatusColor = ExecutionLabels.BatchStatusColor(batch.Status);
            StartedAtText = last is null
                ? $"Lote creado el {ExecutionLabels.Date(batch.CreatedAtUtc)}"
                : $"Inicio de la ejecución {last.Number}: {ExecutionLabels.Date(last.StartedAtUtc)}";
            ExecutionText = last is null
                ? "Sin ejecuciones registradas todavía."
                : $"Ejecución {last.Number} de {batch.Executions.Count}";
            IsBatchRunning = result.Interrupted is null
                && (batch.Status == BatchStatus.EJECUTANDO
                    || last?.Status == BatchStatus.EJECUTANDO);
            BuildPhases(last);
        }

        // T14: la fase 3 COMPLETADA del lote cargado se recuerda para el botón «Enviar correos» y el registro de la
        // corrida en memoria se ata al lote abierto, para que el envío funcione al reabrir la aplicación.
        _snapshotPhase3Completed = batch?.LastExecution?.Phases.Any(
            phase => phase.Phase == 3 && phase.Status == PhaseStatus.COMPLETADA) ?? false;

        if (!IsRunning)
        {
            _batch = CreateLoadedRecorder(batch);
            _batchCompleted = batch?.Status == BatchStatus.COMPLETADO;
        }

        // T3: sin proceso vivo, el lote en EJECUTANDO es una corrida interrumpida y no una corrida en curso: la
        // pantalla ofrece resolverla en lugar de quedar bloqueada.
        ApplyInterruptedExecution(result.Interrupted);

        IsResumeAvailable = result.Resumable is not null;
        ResumeTargetText = result.Resumable is { } resumable
            ? $"Lote {resumable.BatchCode}, ejecución {resumable.Number}: {ExecutionLabels.BatchStatusLabel(resumable.Status)}. " +
              "La continuación de ese lote llega con el bloque B."
            : string.Empty;

        // A92: una sola decisión de fuente; con una corrida viva no toca nada.
        ApplyProgressSource();

        OnPropertyChanged(nameof(ShowsEmptyState));
    }

    /// <summary>
    /// S64: los ítems de las cinco fases se crean una vez por corrida —cada uno con el avance vivo de su fase—
    /// y desde ahí sólo se relee la fila persistida. Recrearlos en cada refresco reiniciaría la animación del
    /// anillo de un paso que ya estaba lleno. Sin ejecución se leen "Sin lote".
    /// </summary>
    private void BuildPhases(ExecutionSnapshot? execution)
    {
        _lastExecution = execution;

        if (!PhasesBoundToCurrentRun())
        {
            foreach (ExecutionPhaseItem stale in Phases)
            {
                stale.Dispose();
            }

            Phases.Clear();

            foreach (int number in PhaseCatalog.Numbers)
            {
                Phases.Add(ExecutionPhaseItem.ForPhase(number, snapshot: null, RunProgress.For(number)));
            }
        }

        foreach (ExecutionPhaseItem item in Phases)
        {
            item.Update(execution);
        }
    }

    /// <summary>Los ítems que hay pertenecen a la corrida en curso: su fase es la de este <see cref="RunProgress"/>.</summary>
    private bool PhasesBoundToCurrentRun() =>
        Phases.Count == PhaseCatalog.Numbers.Count
        && Phases.All(item => ReferenceEquals(item.Progress, RunProgress.For(item.Number)));
}
