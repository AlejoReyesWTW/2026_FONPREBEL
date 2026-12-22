using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;
using FonPrebel.Infrastructure.FileStorage;
using FonPrebel.Presentation.ViewModels.History;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Sección «Historial y reportes» (§2.31, S85, S105, S107 y S121): tabla paginada de lotes guardados, del más
/// reciente al más antiguo, con su fecha, su estado, sus correos y sus PDFs, búsqueda en la base por código de
/// lote o por el correo de alguna persona y detalle expandible de cada lote con su resumen y sus personas.
/// </summary>
/// <remarks>
/// <para>
/// Cada consulta pide a <see cref="IBatchHistoryQuery"/> una página de 10 lotes desde SQLite, en segundo
/// plano. La búsqueda espera un debounce de 350 ms y vuelve a consultar desde la página 1; mientras la
/// sección está visible, un temporizador de 2 s refresca la página y la búsqueda actuales sin consultas
/// solapadas y conservando las filas expandidas.
/// </para>
/// <para>
/// Consultar es de sólo lectura. Las dos únicas acciones que escriben son las de la fila, en
/// <c>HistoryReportActions.cs</c>: descargar el informe de un lote y cancelar un lote con la corrida abierta.
/// </para>
/// </remarks>
public sealed partial class HistoryViewModel : SectionViewModel, IDisposable
{
    private readonly IBatchHistoryQuery _query;
    private bool _hasLoaded;
    private bool _disposed;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _lastRefreshText = "Todavía no se consultaron los lotes.";

    [ObservableProperty]
    private int _currentPage = 1;

    [ObservableProperty]
    private int _totalPages = 1;

    [ObservableProperty]
    private int _totalCount;

    /// <summary>Intervalo del refresco automático mientras la sección está visible (S107); inyectable en pruebas.</summary>
    internal TimeSpan RefreshInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Espera del buscador antes de consultar la base (S105); inyectable en pruebas.</summary>
    internal TimeSpan SearchDebounce { get; set; } = TimeSpan.FromMilliseconds(350);

    public HistoryViewModel(
        IBatchHistoryQuery query,
        IAppConfigurationStore? configuration = null,
        INotificationReportService? notificationReport = null,
        IFolderOpener? folderOpener = null,
        IBatchRecipientService? recipients = null,
        IBatchStateQuery? stateQuery = null,
        IBatchService? batches = null,
        ILiveRunRegistry? liveRuns = null,
        IConfirmationDialog? confirmation = null)
        : base(
            "history",
            "Historial y reportes",
            "Consulta de lotes anteriores, sus ejecuciones, el estado de cada fase y el resultado de cada " +
            "notificación. Desde aquí descargas el informe de un lote y cierras un lote que quedó en ejecución; " +
            "para el resto, la sección es de sólo lectura.")
    {
        ArgumentNullException.ThrowIfNull(query);

        _query = query;
        _configuration = configuration;
        _notificationReport = notificationReport;
        _folderOpener = folderOpener ?? new FolderOpener();
        _stateQuery = stateQuery;
        _batches = batches;
        _liveRuns = liveRuns;
        _confirmation = confirmation;

        RefreshCommand.Execute(null);
    }

    /// <summary>Lotes de la página visible que devolvió la consulta.</summary>
    public ObservableCollection<HistoryBatchRow> Batches { get; } = new();

    /// <summary>Sin lotes guardados: se muestra el estado vacío de la sección.</summary>
    public bool IsEmpty => _hasLoaded && TotalCount == 0 && string.IsNullOrWhiteSpace(SearchText);

    /// <summary>Hay lotes guardados pero ninguno coincide con la búsqueda.</summary>
    public bool HasNoResults => _hasLoaded && !IsEmpty && Batches.Count == 0;

    /// <summary>Hay filas que mostrar en la tabla.</summary>
    public bool HasVisibleBatches => Batches.Count > 0;

    /// <summary>Mensaje del estado sin coincidencias de la búsqueda.</summary>
    public string NoResultsText => $"Ningún lote coincide con la búsqueda «{(SearchText ?? string.Empty).Trim()}».";

    /// <summary>Hay una página anterior disponible.</summary>
    public bool HasPreviousPage => CurrentPage > 1;

    /// <summary>Hay una página siguiente disponible.</summary>
    public bool HasNextPage => CurrentPage < TotalPages;

    /// <summary>Indicador de página y total de lotes de la consulta actual.</summary>
    public string PaginationText =>
        $"Página {CurrentPage} de {TotalPages} · {TotalCount} {(TotalCount == 1 ? "lote" : "lotes")}";

    /// <summary>Se llama al mostrarse la vista: consulta la página actual y arranca el refresco de 2 s.</summary>
    public void Activate()
    {
        if (_disposed)
        {
            return;
        }

        _isActive = true;
        RefreshCommand.Execute(null);
        StartPeriodicRefresh();
    }

    /// <summary>Se llama al cerrarse la vista: detiene el refresco y cancela carga y debounce pendientes.</summary>
    public void Deactivate()
    {
        _isActive = false;
        StopPeriodicRefresh();
        CancelSearchDebounce();
        CancelPendingLoad();
        IsBusy = false;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _isActive = false;
        StopPeriodicRefresh();
        CancelSearchDebounce();
        CancelPendingLoad();
        IsBusy = false;
    }

    /// <summary>Vuelve a consultar la página y la búsqueda actuales en la base.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RefreshAsync()
    {
        if (_disposed)
        {
            return;
        }

        CancelSearchDebounce();
        await LoadPageAsync(CurrentPage, NormalizeSearch(SearchText), showBusy: true).ConfigureAwait(true);
    }

    /// <summary>Consulta en la base la página anterior; en la primera página el comando queda deshabilitado.</summary>
    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private async Task PreviousPageAsync()
    {
        if (_disposed || !CanGoPrevious())
        {
            return;
        }

        CancelSearchDebounce();
        await LoadPageAsync(CurrentPage - 1, NormalizeSearch(SearchText), showBusy: true).ConfigureAwait(true);
    }

    /// <summary>Consulta en la base la página siguiente; en la última página el comando queda deshabilitado.</summary>
    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private async Task NextPageAsync()
    {
        if (_disposed || !CanGoNext())
        {
            return;
        }

        CancelSearchDebounce();
        await LoadPageAsync(CurrentPage + 1, NormalizeSearch(SearchText), showBusy: true).ConfigureAwait(true);
    }

    private bool CanGoPrevious() => !_disposed && CurrentPage > 1;

    private bool CanGoNext() => !_disposed && CurrentPage < TotalPages;

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(NoResultsText));

        if (_disposed)
        {
            return;
        }

        if (CurrentPage != 1)
        {
            CurrentPage = 1;
        }

        ScheduleSearchQuery();
    }

    partial void OnCurrentPageChanged(int value) => NotifyPaginationChanged();

    partial void OnTotalPagesChanged(int value) => NotifyPaginationChanged();

    private static string? NormalizeSearch(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private void NotifyPaginationChanged()
    {
        OnPropertyChanged(nameof(HasPreviousPage));
        OnPropertyChanged(nameof(HasNextPage));
        OnPropertyChanged(nameof(PaginationText));
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// S139: publica la página que llegó de la base reutilizando las filas que ya estaban en pantalla. La fila de
    /// un lote que sigue en la página conserva su instancia —y su expansión— y se actualiza en el sitio; sólo se
    /// agrega la fila nueva y se quita la que ya no está. Así el refresco automático de 2 s no rehace el árbol
    /// visual y la selección de texto y el foco del analista sobreviven. S140: después de los agregados de la
    /// página se refrescan sólo las personas de los lotes que están expandidos.
    /// </summary>
    private async Task ApplyPageAsync(BatchHistoryPage page, CancellationToken cancellationToken)
    {
        DateTime now = DateTime.UtcNow;
        Dictionary<int, HistoryBatchRow> reusable = new();

        foreach (HistoryBatchRow row in Batches)
        {
            reusable[row.BatchId] = row;
        }

        for (int index = 0; index < page.Entries.Count; index++)
        {
            BatchHistoryEntry entry = page.Entries[index];

            if (reusable.Remove(entry.BatchId, out HistoryBatchRow? row))
            {
                row.UpdateFrom(entry, now);
                MoveTo(row, index);
                continue;
            }

            Batches.Insert(
                Math.Min(index, Batches.Count),
                new HistoryBatchRow(entry, now, DownloadReportAsync, CancelBatchAsync, LoadRecipientsOnExpandAsync));
        }

        foreach (HistoryBatchRow stale in reusable.Values)
        {
            Batches.Remove(stale);
        }

        _hasLoaded = true;
        TotalCount = page.TotalCount;
        TotalPages = Math.Max(1, page.TotalPages);
        CurrentPage = Math.Clamp(page.Page, 1, TotalPages);

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(HasVisibleBatches));
        OnPropertyChanged(nameof(NoResultsText));
        NotifyPaginationChanged();
        LastRefreshText = $"Actualizado a las {DateTime.Now:HH:mm:ss}.";

        await RefreshOpenRecipientsAsync(cancellationToken).ConfigureAwait(true);

        // S158 (§2.12.2): en cada carga y cada refresco se mira al disco si el informe de cada lote existe, para
        // habilitar o dejar inactivo su botón de descargar reporte. No se genera nada.
        await RefreshReportAvailabilityAsync().ConfigureAwait(true);
    }

    /// <summary>Coloca la fila en su posición sin sacarla de la lista cuando ya está donde debe.</summary>
    private void MoveTo(HistoryBatchRow row, int index)
    {
        int current = Batches.IndexOf(row);

        if (current >= 0 && current != index)
        {
            Batches.Move(current, index);
        }
    }
}
