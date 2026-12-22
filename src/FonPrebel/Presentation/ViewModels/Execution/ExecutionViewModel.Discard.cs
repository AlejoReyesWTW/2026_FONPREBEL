using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Services;
using FonPrebel.Domain.Enums;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// §2.28 regla 9: al cancelar, la corrida no deja rastro usable. La aplicación no borra: mueve los PDFs a la
/// carpeta de descartados, los marca <c>DESCARTADO</c>, guarda la PLANILLA escrita como evidencia y devuelve la
/// PLANILLA a su ruta y con su nombre original desde el respaldo que esa corrida verificó.
/// </summary>
/// <remarks>
/// <para>
/// Vive aparte de <c>ExecutionViewModel.Cancel.cs</c> para que la cancelación siga siendo el pedido del analista y
/// sus puntos de control, y el descarte —archivos, base y restauración— se lea en su propio archivo, como pide S2.
/// </para>
/// <para>
/// El descarte se atiende en el mismo punto de control que cierra la fase, antes de cerrar el lote: los datos del
/// lote —su identificador, su ejecución y el código de la subcarpeta— siguen a mano, y el estado del lote se
/// escribe después de que los archivos ya quedaron donde deben.
/// </para>
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>El descarte de la corrida cancelada; sin él la pantalla no toca ningún archivo.</summary>
    private readonly IBatchDiscardService? _discard;

    /// <summary>Rutas locales de la aplicación: el último lugar donde viven los descartados (§2.28 regla 12).</summary>
    private readonly AppPaths? _paths;

    /// <summary>
    /// Descarta la corrida cancelada que esta pantalla está corriendo y devuelve lo que hay que decir. Nulo cuando
    /// no hay lote registrado: no se escribió nada, así que no hay archivos que mover ni PLANILLA que restaurar.
    /// </summary>
    private async Task<string?> DiscardCancelledRunAsync()
    {
        if (_batch is not { BatchId: int batchId, ExecutionId: int executionId } recorder)
        {
            return null;
        }

        return await DiscardCancelledRunAsync(batchId, executionId, recorder.Code, recorder.CreatedAtUtc)
            .ConfigureAwait(true);
    }

    /// <summary>
    /// §2.28 regla 9 sobre un lote concreto: el de la corrida viva y también el que se interrumpió sin ningún proceso
    /// que lo estuviera haciendo (Anexo F.10). Cancelar significa lo mismo en los dos casos: no deja rastro usable.
    /// </summary>
    private async Task<string?> DiscardCancelledRunAsync(
        int batchId,
        int executionId,
        string batchCode,
        DateTime? batchCreatedAtUtc = null)
    {
        if (_discard is null)
        {
            return null;
        }

        try
        {
            string folder = await ResolveDiscardedFolderAsync().ConfigureAwait(true);
            DateTime createdAtUtc = batchCreatedAtUtc
                ?? await ReadBatchCreatedAtUtcAsync(batchId).ConfigureAwait(true)
                ?? DateTime.UtcNow;

            BatchDiscardResult result = await _discard
                .DiscardAsync(new BatchDiscardRequest(
                    batchId,
                    executionId,
                    batchCode,
                    folder,
                    createdAtUtc))
                .ConfigureAwait(true);

            Log.Information(
                "{Paso:l}",
                RunTrace.Discarded(batchCode, result.MarkedDiscarded, result.Restore, result.Problems.Count));

            return DiscardNotices.Outcome(result);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Error(exception, "Proceso desde Ejecución: no se pudo descartar la corrida cancelada");

            return DiscardNotices.NotDiscarded(exception.Message);
        }
    }

    /// <summary>
    /// S143: la fecha de creación del lote, leída de la base. Es la que resuelve la carpeta del lote descartado —su
    /// año, su mes en letras y su día—, también cuando el lote se canceló después de una corrida interrumpida.
    /// </summary>
    private async Task<DateTime?> ReadBatchCreatedAtUtcAsync(int batchId)
    {
        if (_stateQuery is null)
        {
            return null;
        }

        BatchStateSnapshot? snapshot = await _stateQuery.GetBatchAsync(batchId).ConfigureAwait(true);

        return snapshot?.CreatedAtUtc;
    }

    /// <summary>
    /// S163 (estructura corregida del analista): la carpeta de descartados es la configurada en la sección de PDFs
    /// y, vacía, la subcarpeta <c>Descartados</c> <b>dentro de la carpeta de los PDFs</b> de la raíz de salida o, si
    /// tampoco hay, dentro de la salida local de la aplicación: <c>&lt;raíz&gt;\PDFs\Descartados</c>. La carpeta de
    /// descartados de primer nivel, al lado de <c>PDFs</c>, ya no existe.
    /// </summary>
    private async Task<string> ResolveDiscardedFolderAsync()
    {
        string? configured = await ReadSettingAsync(AppConfigurationKeys.DiscardedFolder).ConfigureAwait(true);
        string? output = await ReadSettingAsync(AppConfigurationKeys.OutputFolder).ConfigureAwait(true);

        return !string.IsNullOrWhiteSpace(configured)
            ? configured.Trim()
            : BatchFolderResolver.DiscardRoot(output, _paths?.SalidaDirectory) ?? string.Empty;
    }

    /// <summary>Una clave de configuración de texto; nula si no hay almacén o si la clave no se puede leer.</summary>
    private async Task<string?> ReadSettingAsync(string key)
    {
        if (_configuration is null)
        {
            return null;
        }

        ConfigurationReadResult<string> read = await _configuration.ReadTextAsync(key).ConfigureAwait(true);

        return read.Succeeded ? read.Value : null;
    }

    /// <summary>
    /// §2.28 regla 14 y §2.30 r14 (T13): la fase 4 terminó de enviar lo que correspondía y el lote se cierra
    /// <c>COMPLETADO</c> con su hora de fin. Un lote que terminó lo que sabe hacer no puede aparecer como
    /// interrumpido al abrir la aplicación.
    /// </summary>
    private async Task CloseBatchAsCompletedAsync()
    {
        if (_batch is not { } recorder)
        {
            return;
        }

        BatchOperationResult closed = await recorder.CloseAsCompletedAsync().ConfigureAwait(true);

        if (!closed.Succeeded)
        {
            // La corrida terminó bien pero el lote no se pudo cerrar: se dice el motivo y no se afirma lo contrario.
            Log.Warning(
                "Proceso desde Ejecución: el lote {Codigo} terminó pero no se pudo cerrar como completado — {Motivo}",
                recorder.Code,
                closed.Detail);
            ShowNotice((ExecutionNotices.BatchCloseNotRecorded(recorder.Code, closed.Detail), Wpf.Ui.Controls.InfoBarSeverity.Warning));

            return;
        }

        BatchStatusText = ExecutionLabels.BatchStatusLabel(BatchStatus.COMPLETADO);
        BatchStatusColor = ExecutionLabels.BatchStatusColor(BatchStatus.COMPLETADO);
        _batchCompleted = true;
        _phaseThreeCompleted = false;
        NotifySendEmailsChanged();
        Log.Information(
            "Proceso desde Ejecución: lote {Codigo} cerrado como COMPLETADO al terminar la fase 4 (§2.28 regla 14)",
            recorder.Code);
    }
}
