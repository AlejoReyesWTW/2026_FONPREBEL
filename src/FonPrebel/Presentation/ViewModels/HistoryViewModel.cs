using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels.History;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Sección Historial (§2.31, S85): tabla de lotes guardados, del más reciente al más antiguo, con su fecha,
/// su estado, sus correos y sus PDFs, búsqueda por código de lote o por el correo de alguna persona y detalle
/// expandible de cada lote con su resumen y sus personas. Es de sólo lectura: no reanuda, no envía, no
/// descarta y no borra nada.
/// </summary>
/// <remarks>
/// Cada refresco lee todos los lotes desde SQLite con <see cref="IBatchHistoryQuery"/> en segundo plano y
/// arma filas nuevas con la expansión colapsada. El filtrado de la búsqueda se hace en memoria sobre lo ya
/// leído, sin volver a consultar la base. La vista pide un refresco cada vez que se muestra, así los lotes
/// nuevos aparecen al abrir la sección.
/// </remarks>
public sealed partial class HistoryViewModel : SectionViewModel, IDisposable
{
    private readonly IBatchHistoryQuery _query;

    private CancellationTokenSource? _loadCancellation;
    private IReadOnlyList<HistoryBatchRow> _allRows = Array.Empty<HistoryBatchRow>();
    private bool _hasLoaded;
    private bool _disposed;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _lastRefreshText = "Todavía no se consultaron los lotes.";

    public HistoryViewModel(IBatchHistoryQuery query)
        : base(
            "history",
            "Historial",
            "Consulta de lotes anteriores, sus ejecuciones, el estado de cada fase y el resultado de cada notificación. Sólo lectura.")
    {
        ArgumentNullException.ThrowIfNull(query);

        _query = query;

        RefreshCommand.Execute(null);
    }

    /// <summary>Lotes visibles: todos los guardados o, con texto en la búsqueda, sólo los que coinciden.</summary>
    public ObservableCollection<HistoryBatchRow> Batches { get; } = new();

    /// <summary>Sin lotes guardados: se muestra el estado vacío de la sección.</summary>
    public bool IsEmpty => _hasLoaded && _allRows.Count == 0;

    /// <summary>Hay lotes guardados pero ninguno coincide con la búsqueda.</summary>
    public bool HasNoResults => _hasLoaded && _allRows.Count > 0 && Batches.Count == 0;

    /// <summary>Hay filas que mostrar en la tabla.</summary>
    public bool HasVisibleBatches => Batches.Count > 0;

    /// <summary>Mensaje del estado sin coincidencias de la búsqueda.</summary>
    public string NoResultsText => $"Ningún lote coincide con la búsqueda «{SearchText.Trim()}».";

    /// <summary>Se llama al mostrarse la vista: vuelve a leer los lotes para que aparezcan los nuevos.</summary>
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

    /// <summary>Vuelve a leer todos los lotes desde la base y rearma las filas con la expansión colapsada.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RefreshAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancellationTokenSource cancellation = new();
        CancellationTokenSource? previous = Interlocked.Exchange(ref _loadCancellation, cancellation);
        previous?.Cancel();
        previous?.Dispose();

        CancellationToken cancellationToken = cancellation.Token;

        IsBusy = true;

        try
        {
            IReadOnlyList<BatchHistoryEntry> entries = await Task
                .Run(() => _query.ListBatchesAsync(cancellationToken), cancellationToken)
                .ConfigureAwait(true);

            if (cancellationToken.IsCancellationRequested || _disposed)
            {
                return;
            }

            _allRows = entries.Select(entry => new HistoryBatchRow(entry)).ToArray();
            _hasLoaded = true;
            ApplyFilter();
            LastRefreshText = $"Actualizado a las {DateTime.Now:HH:mm:ss}.";
        }
        catch (OperationCanceledException)
        {
            // Un refresco nuevo o el cierre de la vista canceló esta lectura: no se pisa nada.
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                IsBusy = false;
            }
        }
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    /// <summary>
    /// Filtra en memoria por código de lote o por el correo de alguna de sus personas, sin distinguir
    /// mayúsculas; sin texto se muestran todos. Las filas son las mismas, así su expansión no se pierde.
    /// </summary>
    private void ApplyFilter()
    {
        string needle = SearchText?.Trim() ?? string.Empty;

        IEnumerable<HistoryBatchRow> visible = needle.Length == 0
            ? _allRows
            : _allRows.Where(row => Matches(row, needle));

        Batches.Clear();

        foreach (HistoryBatchRow row in visible)
        {
            Batches.Add(row);
        }

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(HasVisibleBatches));
        OnPropertyChanged(nameof(NoResultsText));
    }

    private static bool Matches(HistoryBatchRow row, string needle) =>
        row.Code.Contains(needle, StringComparison.OrdinalIgnoreCase)
        || row.Recipients.Any(recipient =>
            recipient.Email.Contains(needle, StringComparison.OrdinalIgnoreCase));

    private void CancelPendingLoad()
    {
        CancellationTokenSource? pending = Interlocked.Exchange(ref _loadCancellation, null);
        pending?.Cancel();
        pending?.Dispose();
    }
}
