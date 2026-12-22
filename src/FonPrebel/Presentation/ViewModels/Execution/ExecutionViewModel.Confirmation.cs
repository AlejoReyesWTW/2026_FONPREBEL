using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels.Execution;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// La confirmación de la escritura de la PLANILLA (fase 2): el analista ve la ruta, los conteos y dónde queda el
/// respaldo verificado antes de que se toque el archivo del analista.
/// </summary>
/// <remarks>
/// Vive aparte de <c>ExecutionViewModel.RunContext.cs</c> para que ese archivo quede dentro del tope de líneas (S2).
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>
    /// La escritura nunca arranca sola: el analista ve la ruta, los conteos y dónde queda el respaldo antes de
    /// confirmar. El destino del respaldo llega resuelto por <c>BatchFolderResolver</c> (S143).
    /// </summary>
    private static bool ConfirmWrite(
        IConfirmationDialog dialog,
        string planillaPath,
        PlanillaFillPlan plan,
        string backupDestination)
    {
        string message =
            $"Se va a escribir en este archivo:\n\n{planillaPath}\n\n" +
            ExecutionNotices.ConfirmationGroups(plan) +
            $"Cuotas a completar: {plan.Values.Count}.\n" +
            $"Totales por grupo: {plan.Totals.Count}.\n" +
            $"Celdas a combinar: {RunTrace.Combinations(plan)}.\n\n" +
            $"Antes de escribir se guarda una copia de respaldo del archivo en {backupDestination}. " +
            "Si algo falla, el archivo original no se toca.\n\n" +
            "El archivo se sobrescribe en el lugar y no se puede deshacer. ¿Escribir?";

        return dialog.Confirm("Escribir la PLANILLA", message);
    }
}
