using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;
using Wpf.Ui.Controls;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// §2.27 «Las dos paradas» (S67): «Cancelar y deshacer» y «Detener aquí» comparten los puntos de control de la
/// corrida, pero cada una tiene su nombre, su modal y su efecto propios.
/// </summary>
/// <remarks>
/// «Cancelar y deshacer» restaura la PLANILLA, mueve los PDFs a descartados y marca el lote; «Detener aquí» corta la
/// tanda sin borrar ni mover nada y deja la PLANILLA como quedó escrita, los PDFs donde están y los correos enviados
/// como enviados. Los dos textos del modal de cancelación son constantes públicas porque son el contrato que la
/// prueba del analista fija palabra por palabra (§2.27 regla 3).
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>Nombre de la parada que restaura la PLANILLA y mueve los PDFs a descartados.</summary>
    public const string CancelAndUndoLabel = "Cancelar y deshacer";

    /// <summary>Título del modal de «Cancelar y deshacer».</summary>
    public const string CancelConfirmationTitle = "Cancelar y deshacer";

    /// <summary>
    /// §2.27 reglas 1 y 3: el modal de «Cancelar y deshacer» dice sin adornos qué se deshace y qué no se puede
    /// deshacer: los correos ya enviados no se pueden desenviar.
    /// </summary>
    public const string CancelConfirmationMessage =
        "Vas a cancelar la ejecución que está en curso.\n\n" +
        "La PLANILLA vuelve a como estaba antes de esta corrida: la aplicación la restaura desde el respaldo " +
        "que guardó antes de escribir.\n\n" +
        "Los PDFs que ya se generaron se mueven a la carpeta de descartados y no se tendrán en cuenta para el " +
        "envío de correos.\n\n" +
        "Los correos ya enviados no se pueden desenviar: un correo que salió, salió. Los que faltaban no salen.\n\n" +
        "El lote se descarta: queda como CANCELADO_POR_ANALISTA, no se reanuda, no se vuelve a procesar y no " +
        "se le envían correos.\n\n" +
        "La cancelación se atiende al terminar el paso que está en curso: no se interrumpe la escritura de un " +
        "archivo.\n\n" +
        "¿Cancelar esta ejecución?";

    /// <summary>Etiqueta del botón que confirma «Cancelar y deshacer».</summary>
    public const string CancelConfirmLabel = "Sí, cancelar y deshacer";

    /// <summary>Etiqueta del botón que rechaza el modal de «Cancelar y deshacer».</summary>
    public const string CancelDeclineLabel = "No, seguir";

    /// <summary>Nombre de la parada que corta la tanda sin borrar ni mover nada.</summary>
    public const string StopHereActionLabel = "Detener aquí";

    /// <summary>Título del modal de «Detener aquí».</summary>
    public const string StopHereConfirmationTitle = "Detener aquí";

    /// <summary>§2.27 reglas 2 y 3: el modal de «Detener aquí» dice qué se conserva y qué queda sin hacer.</summary>
    public const string StopHereConfirmationMessage =
        "Vas a detener la corrida aquí.\n\n" +
        "La corrida se detiene al terminar el paso que está en curso: no se interrumpe la escritura de la PLANILLA, " +
        "de un PDF ni de un correo, y los correos se atienden entre correo y correo.\n\n" +
        "No se borra ni se mueve nada: la PLANILLA queda como quedó escrita, los PDFs quedan donde están y los " +
        "correos ya enviados quedan ENVIADO; el resto queda PENDIENTE.\n\n" +
        "El lote queda como TERMINADO_POR_ANALISTA («Terminado por el analista»): no se reanuda y no se le envían " +
        "más correos. Ya puedes iniciar una ejecución nueva.\n\n" +
        "¿Detener la corrida aquí?";

    /// <summary>§2.27 r5: modal de «Detener aquí» con el lote esperando envío o ya completado.</summary>
    public const string StopHereLoadedConfirmationMessage =
        "Vas a detener el proceso aquí.\n\n" +
        "No se borra ni se mueve nada: la PLANILLA queda como quedó escrita, los PDFs quedan donde están y los " +
        "correos ya enviados quedan ENVIADO; los que faltaban no salen.\n\n" +
        "El lote queda como TERMINADO_POR_ANALISTA («Terminado por el analista»): no se reanuda y no se le envían " +
        "más correos. Ya puedes iniciar una ejecución nueva.\n\n" +
        "¿Detener el proceso aquí?";

    /// <summary>Etiqueta del botón que confirma «Detener aquí».</summary>
    public const string StopHereConfirmLabel = "Sí, detener aquí";

    /// <summary>Etiqueta del botón que rechaza el modal de «Detener aquí».</summary>
    public const string StopHereDeclineLabel = "No, seguir";

    /// <summary>
    /// Verdadero cuando la parada pedida es «Cancelar y deshacer», que descarta archivos y restaura la PLANILLA;
    /// falso cuando es «Detener aquí», que no toca ningún archivo.
    /// </summary>
    private bool _stopDiscardsChanges = true;

    /// <summary>Código con el que queda cerrada la fase en curso al detenerse aquí (§2.27 regla 4).</summary>
    internal const string StopHereErrorCode = "TERMINADO_POR_ANALISTA";

    /// <summary>
    /// El botón «Detener aquí» se muestra mientras hay una ejecución en curso o un lote cargado esperando envío o
    /// ya completado (§2.27 r5), y la parada no se atendió todavía (B5): pedirla lo deshabilita, pero no lo esconde
    /// hasta que la corrida de verdad se detiene.
    /// </summary>
    public bool ShowsStopHereAction => (IsRunning || HasLoadedStoppableLot) && !_cancelHonoured;

    /// <summary>El texto del botón «Detener aquí».</summary>
    public string StopHereActionText => StopHereActionLabel;

    /// <summary>«Detener aquí» se habilita con la ejecución en curso o con el lote esperando envío o completado.</summary>
    public bool CanStopHere => (IsRunning || HasLoadedStoppableLot) && !IsBusy && !IsCancelRequested && !_cancelHonoured;

    /// <summary>Por qué está deshabilitado «Detener aquí» o qué hace cuando está habilitado.</summary>
    public string StopHereToolTip => IsRunning
        ? StopNotices.StopHereExplanation
        : HasLoadedStoppableLot
            ? StopNotices.StopHereLoadedExplanation
            : StopNotices.StopHereUnavailable;

    /// <summary>
    /// §2.27 reglas 2, 3, 5 y 6: pregunta en su propio modal y, con la confirmación, pide detener la corrida aquí sin
    /// borrar ni mover nada. Con el lote esperando envío o completado lo marca terminado en el acto. Cerrar el modal
    /// sin confirmar deja todo como estaba.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanStopHere))]
    private async Task StopHere()
    {
        if (!CanStopHere || _disposed || IsCancelRequested || _confirmationDialog is null)
        {
            return;
        }

        bool loaded = !IsRunning && HasLoadedStoppableLot;

        if (!ConfirmStopHere(_confirmationDialog, loaded))
        {
            return;
        }

        if (loaded)
        {
            await StopLoadedLotAsync(undoes: false).ConfigureAwait(true);

            return;
        }

        // §2.27 «Las dos paradas»: «Detener aquí» es la parada que no restaura ni mueve nada.
        _stopDiscardsChanges = false;
        IsCancelRequested = true;

        // B5: si la tanda está esperando la sesión o el doble factor, la espera se corta en el acto.
        CancelEmailWaitOnStop();

        ShowNotice((StopNotices.StopHereRequestedNotice, InfoBarSeverity.Warning));
        StopHereCommand.NotifyCanExecuteChanged();

        // §2.29 regla 3: el pedido del analista queda en la bitácora con el lote al que se refiere.
        Log.Information(
            "El analista detuvo la corrida aquí — lote {Lote}; se detiene al terminar el paso en curso sin tocar archivos",
            string.IsNullOrWhiteSpace(_batch?.Code) ? "sin lote registrado" : _batch.Code);
    }

    /// <summary>
    /// B5 (§2.30 r12): al pedir cualquiera de las dos paradas se cancela en el acto la espera de sesión o de doble
    /// factor de la tanda de correos. Sin esto, la corrida quedaba esperando para siempre en la ventana de Edge.
    /// </summary>
    private void CancelEmailWaitOnStop()
    {
        CancellationTokenSource? wait = _stopWaitCancellation;

        try
        {
            wait?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // La tanda ya terminó y soltó el token: no hay ninguna espera que cancelar.
        }
    }

    /// <summary>El modal propio de «Detener aquí», con sus etiquetas claras (§2.27 regla 3).</summary>
    private static bool ConfirmStopHere(IConfirmationDialog dialog, bool loaded) =>
        dialog.Confirm(
            StopHereConfirmationTitle,
            loaded ? StopHereLoadedConfirmationMessage : StopHereConfirmationMessage,
            StopHereConfirmLabel,
            StopHereDeclineLabel);
}
