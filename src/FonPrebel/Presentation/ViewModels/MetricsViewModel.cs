using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;
using FonPrebel.Domain.Entities;
using FonPrebel.Presentation.ViewModels.Metrics;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Sección Métricas (ficha V5, §2.22): indicadores acumulados e históricos calculados siempre desde SQLite,
/// filtrables por periodo y por lote, con numerador y denominador visibles en los porcentajes.
/// </summary>
/// <remarks>
/// Cada refresco lee los lotes y los destinatarios del alcance en una sola consulta y publica tarjetas nuevas de
/// una sola vez, sin mutar la colección que la vista recorre. La lectura corre en segundo plano, se serializa y
/// se cancela al cerrar la vista, así la interfaz nunca se congela ni muestra un número inventado.
/// </remarks>
public sealed partial class MetricsViewModel : SectionViewModel, IDisposable
{
    private readonly IBatchStateQuery _stateQuery;
    private readonly IBatchRecipientService _recipientService;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly SynchronizationContext? _uiContext =
        SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext ? SynchronizationContext.Current : null;
    private CancellationTokenSource? _loadCancellation;
    private long _refreshVersion;
    private MetricsTotals _totals = MetricsTotals.Empty;
    private bool _suppressReload;
    private bool _hasLoaded;
    private bool _disposed;

    [ObservableProperty]
    private BatchFilterOption? _selectedOption;

    [ObservableProperty]
    private PeriodFilterOption? _selectedPeriod;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _lastRefreshText = "Todavía no se leyeron los indicadores.";

    [ObservableProperty]
    private string _noticeText = string.Empty;

    [ObservableProperty]
    private bool _hasNotice;

    [ObservableProperty]
    private string _readErrorText = string.Empty;

    [ObservableProperty]
    private bool _hasReadError;

    public MetricsViewModel(IBatchStateQuery stateQuery, IBatchRecipientService recipientService)
        : base(
            "metrics",
            "Métricas",
            "Indicadores acumulados calculados desde la base local, filtrables por periodo y por lote, con numerador y denominador visibles. Los indicadores que la especificación deja pendientes se muestran marcados como pendientes.")
    {
        ArgumentNullException.ThrowIfNull(stateQuery);
        ArgumentNullException.ThrowIfNull(recipientService);

        _stateQuery = stateQuery;
        _recipientService = recipientService;
        _selectedOption = BatchFilterOption.AllBatches;
        _selectedPeriod = PeriodFilterOption.AllPeriods;

        // La pantalla nunca arranca vacía: primero se ven las tarjetas en cero y el refresco las completa.
        Apply(_totals);
    }

    /// <summary>Entradas del selector: "Todos los lotes" y un ítem por lote guardado.</summary>
    [ObservableProperty]
    private ObservableCollection<BatchFilterOption> _batchOptions = new() { BatchFilterOption.AllBatches };

    /// <summary>Entradas del selector de periodo: "Todos los periodos" y un ítem por año y mes con lotes (S129).</summary>
    [ObservableProperty]
    private ObservableCollection<PeriodFilterOption> _periodOptions = new() { PeriodFilterOption.AllPeriods };

    /// <summary>Tarjetas del tablero, en orden de lectura.</summary>
    [ObservableProperty]
    private ObservableCollection<MetricCard> _cards = new();

    /// <summary>Se llama al mostrarse la vista: vuelve a leer los indicadores desde la base.</summary>
    public void Activate()
    {
        if (_disposed)
        {
            return;
        }

        RefreshCommand.Execute(null);
    }

    /// <summary>Se llama al cerrarse la vista: cancela la lectura pendiente.</summary>
    public void Deactivate() => CancelPendingLoad();

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        CancelPendingLoad();
    }

    /// <summary>Vuelve a leer lotes, ejecuciones, destinatarios, envíos y PDFs, y rearma las tarjetas.</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (_disposed)
        {
            return;
        }

        long version = Interlocked.Increment(ref _refreshVersion);
        CancellationTokenSource cancellation = new();
        TryCancel(Interlocked.Exchange(ref _loadCancellation, cancellation));

        CancellationToken cancellationToken = cancellation.Token;
        BatchFilterOption scope = SelectedOption ?? BatchFilterOption.AllBatches;
        PeriodFilterOption period = SelectedPeriod ?? PeriodFilterOption.AllPeriods;
        bool entered = false;

        IsBusy = true;

        try
        {
            await _loadGate.WaitAsync(cancellationToken).ConfigureAwait(true);
            entered = true;

            if (IsStale(version, cancellationToken))
            {
                return;
            }

            MetricsLoadResult result = await Task
                .Run(() => LoadAsync(scope, period, cancellationToken), cancellationToken)
                .ConfigureAwait(true);

            RunOnUiContext(() =>
            {
                if (IsStale(version, cancellationToken))
                {
                    return;
                }

                ApplyOptions(result.Options, result.Periods);
                Apply(result.Totals);
                ReadErrorText = result.Totals.RecipientsComplete ? string.Empty : ExplainPartialRead(result);
                HasReadError = !result.Totals.RecipientsComplete;
                _hasLoaded = true;
                UpdateNotice();
                LastRefreshText = $"Actualizado a las {DateTime.Now:HH:mm:ss}.";
            });
        }
        catch (OperationCanceledException)
        {
            // Un refresco nuevo o el cierre de la vista canceló esta lectura: no se pisa nada.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            RunOnUiContext(() =>
            {
                if (IsStale(version, cancellationToken))
                {
                    return;
                }

                ReadErrorText = $"No se pudieron calcular los indicadores: {exception.Message}";
                HasReadError = true;
            });
        }
        finally
        {
            if (entered)
            {
                _loadGate.Release();
            }

            Interlocked.CompareExchange(ref _loadCancellation, null, cancellation);

            if (version == Volatile.Read(ref _refreshVersion))
            {
                IsBusy = false;
            }

            cancellation.Dispose();
        }
    }

    private bool IsStale(long version, CancellationToken cancellationToken) => _disposed || cancellationToken.IsCancellationRequested || version != Volatile.Read(ref _refreshVersion);


    /// <summary>
    /// Lee la base una vez por consulta: lotes y ejecuciones en una sola lista, y los destinatarios de todos
    /// los lotes del alcance en una sola consulta (S120: nunca una consulta por lote ni contadores paralelos).
    /// </summary>
    private async Task<MetricsLoadResult> LoadAsync(
        BatchFilterOption scope,
        PeriodFilterOption period,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<BatchSummary> batches = await _stateQuery
            .ListBatchesAsync(cancellationToken)
            .ConfigureAwait(false);

        // S129: el periodo acota primero el histórico y el lote se combina encima, así la consulta de
        // destinatarios sigue siendo una sola para los lotes que quedan en el alcance. Un lote que no es del
        // periodo elegido no filtra: el tablero muestra el periodo completo y el selector vuelve a «Todos los lotes».
        IReadOnlyList<BatchSummary> periodBatches = period.Apply(batches);
        List<BatchSummary> inScope = scope.BatchId is int batchId
            && periodBatches.Any(batch => batch.BatchId == batchId)
                ? periodBatches.Where(batch => batch.BatchId == batchId).ToList()
                : periodBatches.ToList();

        IReadOnlyList<BatchRecipient> recipients = Array.Empty<BatchRecipient>();
        int failedReads = 0;
        string? failureDetail = null;

        if (inScope.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            BatchOperationResult<IReadOnlyList<BatchRecipient>> listed = await _recipientService
                .ListByBatchIdsAsync(inScope.Select(batch => batch.BatchId).ToArray(), cancellationToken)
                .ConfigureAwait(false);

            if (listed.Succeeded && listed.Value is not null)
            {
                recipients = listed.Value;
            }
            else
            {
                failedReads = inScope.Count;
                failureDetail = listed.Detail;
            }
        }

        return new MetricsLoadResult(
            BatchFilterOption.ComputeOptions(periodBatches),
            PeriodFilterOption.ComputeOptions(batches),
            MetricsTotals.From(inScope, recipients, failedReads),
            failureDetail);
    }

    /// <summary>Reemplaza las entradas de los selectores sin disparar una lectura por cada cambio.</summary>
    private void ApplyOptions(IReadOnlyList<BatchFilterOption> options, IReadOnlyList<PeriodFilterOption> periods)
    {
        int? previousBatchId = SelectedOption?.BatchId;
        (int? Year, int? Month) previousPeriod = (SelectedPeriod?.Year, SelectedPeriod?.Month);

        BatchFilterOption selected = options.FirstOrDefault(option => option.BatchId == previousBatchId)
            ?? BatchFilterOption.AllBatches;
        PeriodFilterOption selectedPeriod = periods.FirstOrDefault(
                option => (option.Year, option.Month) == previousPeriod)
            ?? PeriodFilterOption.AllPeriods;

        _suppressReload = true;

        try
        {
            BatchOptions = new ObservableCollection<BatchFilterOption>(options);
            PeriodOptions = new ObservableCollection<PeriodFilterOption>(periods);
            SelectedPeriod = selectedPeriod;

            // El lote elegido sólo se conserva si sigue en el periodo; si no, vuelve a «Todos los lotes».
            SelectedOption = selected;
        }
        finally
        {
            _suppressReload = false;
        }
    }

    private void Apply(MetricsTotals totals)
    {
        _totals = totals;
        Cards = new ObservableCollection<MetricCard>(MetricsCardBuilder.Build(totals, ScopeText()));
    }

    /// <summary>Textos del alcance para los rótulos: global o un lote concreto, y el periodo si lo hay.</summary>
    private string ScopeText()
    {
        string scope = SelectedOption is { BatchId: int } option && !string.IsNullOrWhiteSpace(option.Code)
            ? $"el lote {option.Code}"
            : "todos los lotes";

        return SelectedPeriod is { Year: not null, Display: var display }
            ? $"{scope}, del periodo {display}"
            : scope;
    }

    /// <summary>Leyenda que explica por qué los contadores están en cero.</summary>
    private void UpdateNotice()
    {
        if (!_hasLoaded || HasReadError)
        {
            HasNotice = false;
            NoticeText = string.Empty;

            return;
        }

        if (_totals.BatchCount == 0)
        {
            NoticeText = SelectedOption?.BatchId is not null || SelectedPeriod?.Year is not null
                ? "No hay lotes en el alcance elegido: los contadores están en cero."
                : "Todavía no hay lotes procesados: los contadores están en cero hasta que se registre el primer lote.";
        }
        else if (_totals.RecipientCount == 0 && SelectedOption?.BatchId is not null)
        {
            NoticeText = $"El lote {SelectedOption.Code} todavía no tiene destinatarios registrados: los contadores de envíos y PDFs están en cero.";
        }
        else if (_totals.RecipientCount == 0)
        {
            NoticeText = "Los lotes registrados todavía no tienen destinatarios: los contadores de envíos y PDFs están en cero.";
        }
        else
        {
            HasNotice = false;
            NoticeText = string.Empty;

            return;
        }

        HasNotice = true;
    }

    /// <summary>
    /// S126 (R3-004): explica el fallo de la consulta masiva nombrando cuántos lotes se perdieron, porque sin
    /// destinatarios los contadores de envíos y PDFs quedan incompletos y no se pueden leer como el total.
    /// </summary>
    private static string ExplainPartialRead(MetricsLoadResult result)
    {
        bool single = result.Totals.FailedBatchReads == 1;
        string batches = single ? "1 lote" : $"{result.Totals.FailedBatchReads} lotes";
        string detail = string.IsNullOrWhiteSpace(result.FailureDetail) ? string.Empty : $" {result.FailureDetail}";

        return $"No se pudieron leer los destinatarios de {batches}: los contadores de destinatarios, envíos y PDFs " +
            $"no incluyen a {(single ? "ese lote" : "esos lotes")} y no están completos.{detail}";
    }

    private void CancelPendingLoad() =>
        TryCancel(Interlocked.Exchange(ref _loadCancellation, null));

    private static void TryCancel(CancellationTokenSource? cancellation)
    {
        try
        {
            cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // La lectura anterior terminó justo mientras se cancelaba.
        }
    }

    private void RunOnUiContext(Action action)
    {
        SynchronizationContext? context = _uiContext;

        if (context is null || SynchronizationContext.Current == context)
        {
            action();
            return;
        }

        context.Send(_ => action(), null);
    }

    partial void OnSelectedOptionChanged(BatchFilterOption? value)
    {
        if (_suppressReload || _disposed)
        {
            return;
        }

        RefreshCommand.Execute(null);
    }

    partial void OnSelectedPeriodChanged(PeriodFilterOption? value)
    {
        if (_suppressReload || _disposed)
        {
            return;
        }

        RefreshCommand.Execute(null);
    }

    /// <summary>Resultado de una lectura: entradas de los selectores, contadores y, si falló, el motivo.</summary>
    private sealed record MetricsLoadResult(
        IReadOnlyList<BatchFilterOption> Options,
        IReadOnlyList<PeriodFilterOption> Periods,
        MetricsTotals Totals,
        string? FailureDetail);
}
