using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;
using Serilog;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Sección de llenado del Consolidado 2 (apartado 2.12 y Anexo H). Elige la hoja de cada libro, revisa
/// qué se escribiría y recién después habilita la escritura: el analista ve el informe antes de que se
/// toque el archivo.
///
/// No crea copias ni archivos nuevos: escribe en la ruta configurada en la sección de rutas.
/// </summary>
public sealed partial class FillSettingsViewModel : SettingsSectionViewModel
{
    private readonly FileRoutesSettingsViewModel _routes;
    private readonly IAppConfigurationStore _store;
    private readonly IWorkbookReader _reader;
    private readonly IPlanillaFillCalculator _calculator;
    private readonly IWorkbookWriter _writer;

    private PlanillaFillPlan? _plan;
    private WorkbookSheet? _target;

    [ObservableProperty]
    private string _consolidatedSheet = string.Empty;

    [ObservableProperty]
    private string _planillaSheet = string.Empty;

    [ObservableProperty]
    private string _report = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _hasReport;

    [ObservableProperty]
    private bool _canWrite;

    [ObservableProperty]
    private bool _isBusy;

    public FillSettingsViewModel(
        FileRoutesSettingsViewModel routes,
        IAppConfigurationStore store,
        IWorkbookReader reader,
        IPlanillaFillCalculator calculator,
        IWorkbookWriter writer,
        TimeSpan? minimumIndicatorDuration = null)
        : base(minimumIndicatorDuration)
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(calculator);
        ArgumentNullException.ThrowIfNull(writer);

        _routes = routes;
        _store = store;
        _reader = reader;
        _calculator = calculator;
        _writer = writer;
    }

    /// <summary>Hojas disponibles en el Consolidado 1.</summary>
    public ObservableCollection<string> ConsolidatedSheets { get; } = [];

    /// <summary>Hojas disponibles en el Consolidado 2.</summary>
    public ObservableCollection<string> PlanillaSheets { get; } = [];

    /// <summary>Informe de la revisión, con lo que se escribiría y lo que no.</summary>
    public string ReportText => Report;

    /// <summary>Lee las hojas de los dos libros configurados y llena los desplegables.</summary>
    [RelayCommand]
    private async Task RefreshSheetsAsync()
    {
        await RunAsync(async () =>
        {
            string consolidatedPath = _routes.Route1.Value;
            string planillaPath = _routes.Route3.Value;

            if (consolidatedPath.Length == 0 || planillaPath.Length == 0)
            {
                StatusMessage = "Configurá primero la ruta del Consolidado 1 y la del Consolidado 2.";
                return false;
            }

            IReadOnlyList<string> consolidated = await Task.Run(() => _reader.ListSheets(consolidatedPath)).ConfigureAwait(true);
            IReadOnlyList<string> planilla = await Task.Run(() => _reader.ListSheets(planillaPath)).ConfigureAwait(true);

            Fill(ConsolidatedSheets, consolidated);
            Fill(PlanillaSheets, planilla);

            await RestoreStoredSheetsAsync().ConfigureAwait(true);

            StatusMessage = $"Consolidado 1: {consolidated.Count} hoja(s). Consolidado 2: {planilla.Count} hoja(s).";
            Log.Information("Ensayos: hojas leídas del Consolidado 1 ({Consolidado}) y del Consolidado 2 ({Planilla})", consolidated.Count, planilla.Count);

            return true;
        }).ConfigureAwait(true);
    }

    /// <summary>
    /// Calcula el llenado y muestra el informe. No escribe nada: habilita la escritura sólo si no hay
    /// conflictos.
    /// </summary>
    [RelayCommand]
    private async Task ReviewAsync()
    {
        await RunAsync(async () =>
        {
            _plan = null;
            _target = null;
            CanWrite = false;
            HasReport = false;

            if (ConsolidatedSheet.Length == 0 || PlanillaSheet.Length == 0)
            {
                StatusMessage = "Elegí la hoja del Consolidado 1 y la del Consolidado 2.";
                return false;
            }

            string consolidatedPath = _routes.Route1.Value;
            string planillaPath = _routes.Route3.Value;

            await PersistSheetsAsync().ConfigureAwait(true);

            WorkbookSheet source = await Task.Run(() => _reader.ReadSheet(consolidatedPath, ConsolidatedSheet)).ConfigureAwait(true);
            WorkbookSheet target = await Task.Run(() => _reader.ReadSheet(planillaPath, PlanillaSheet)).ConfigureAwait(true);

            PlanillaFillPlan plan = _calculator.Build(source, target);

            _plan = plan;
            _target = target;
            Report = BuildReport(source, target, plan);
            HasReport = true;

            if (plan.BlockingIssues.Count > 0)
            {
                StatusMessage = "Faltan columnas obligatorias: no se puede escribir.";
                Log.Warning("Ensayos: el plan quedó bloqueado — {Motivos}", string.Join(" | ", plan.BlockingIssues));
                return true;
            }

            if (plan.Conflicts.Count > 0)
            {
                StatusMessage = $"Hay {plan.Conflicts.Count} conflicto(s). No se escribe nada hasta resolverlos.";
                Log.Warning("Ensayos: {Conflictos} conflicto(s) — no se escribe", plan.Conflicts.Count);
                return true;
            }

            CanWrite = plan.HasWork;
            StatusMessage = plan.HasWork
                ? "Revisá el informe y, si está bien, presioná Escribir."
                : "No hay nada que escribir: las celdas ya tienen el valor del Consolidado 1.";

            return true;
        }).ConfigureAwait(true);
    }

    /// <summary>Escribe el llenado revisado. Es el paso que toca el archivo.</summary>
    [RelayCommand]
    private async Task WriteAsync()
    {
        await RunAsync(async () =>
        {
            if (_plan is null || _target is null || !CanWrite)
            {
                StatusMessage = "Primero revisá el llenado.";
                return false;
            }

            string planillaPath = _routes.Route3.Value;
            PlanillaFillPlan plan = _plan;
            WorkbookSheet target = _target;

            WorkbookWriteResult result = await Task.Run(() => _writer.Apply(planillaPath, target, plan)).ConfigureAwait(true);

            CanWrite = false;
            HasReport = false;
            _plan = null;
            _target = null;

            StatusMessage = "Escrito: " + result.Summary + ". Revisá el informe del archivo para confirmarlo.";
            Log.Information("Ensayos: llenado escrito — {Resumen}", result.Summary);

            return true;
        }).ConfigureAwait(true);
    }

    /// <inheritdoc />
    public override Task<ConfigurationStoreOutcome> LoadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ConfigurationStoreOutcome.Succeeded);

    /// <inheritdoc />
    public override Task<ConfigurationWriteResult> SaveAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ConfigurationWriteResult.Success);

    private async Task RestoreStoredSheetsAsync()
    {
        ConfigurationReadResult<string> consolidated = await _store
            .ReadTextAsync(AppConfigurationKeys.ConsolidatedSheet)
            .ConfigureAwait(true);

        ConfigurationReadResult<string> planilla = await _store
            .ReadTextAsync(AppConfigurationKeys.PlanillaSheet)
            .ConfigureAwait(true);

        if (consolidated.Succeeded && ConsolidatedSheets.Contains(consolidated.Value ?? string.Empty))
        {
            ConsolidatedSheet = consolidated.Value ?? string.Empty;
        }

        if (planilla.Succeeded && PlanillaSheets.Contains(planilla.Value ?? string.Empty))
        {
            PlanillaSheet = planilla.Value ?? string.Empty;
        }
    }

    private async Task PersistSheetsAsync()
    {
        await _store.WriteTextAsync(AppConfigurationKeys.ConsolidatedSheet, ConsolidatedSheet).ConfigureAwait(true);
        await _store.WriteTextAsync(AppConfigurationKeys.PlanillaSheet, PlanillaSheet).ConfigureAwait(true);
    }

    private static void Fill(ObservableCollection<string> target, IReadOnlyList<string> values)
    {
        target.Clear();

        foreach (string value in values)
        {
            target.Add(value);
        }
    }

    private static string BuildReport(WorkbookSheet source, WorkbookSheet target, PlanillaFillPlan plan)
    {
        System.Text.StringBuilder builder = new();
        builder.AppendLine(CultureInfo.InvariantCulture, $"Consolidado 1: \"{source.SheetName}\" — {source.Count} filas.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Consolidado 2: \"{target.SheetName}\" — {target.Count} filas.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Cuotas a completar: {plan.Values.Count}.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Totales por grupo: {plan.Totals.Count}.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Celdas a combinar: {plan.Merges.Count(merge => merge.FirstRow != merge.LastRow)}.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Filas sin dato de origen: {plan.Skipped.Count}.");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Conflictos: {plan.Conflicts.Count}.");

        foreach (string issue in plan.BlockingIssues)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"  FALTA: {issue}");
        }

        foreach (PlanillaFillSkip skip in plan.Skipped.Take(10))
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"  sin dato: {skip.Reason}");
        }

        foreach (PlanillaFillConflict conflict in plan.Conflicts.Take(10))
        {
            builder.AppendLine(
                CultureInfo.InvariantCulture,
                $"  conflicto fila {conflict.RowNumber} [{conflict.Header}]: el archivo dice {conflict.CurrentValue} y el consolidado {conflict.ExpectedValue}.");
        }

        return builder.ToString();
    }

    private async Task RunAsync(Func<Task<bool>> action)
    {
        IsBusy = true;

        try
        {
            await action().ConfigureAwait(true);
        }
        catch (WorkbookReadException error)
        {
            StatusMessage = "No se pudo leer el libro: " + error.Message;
            Log.Warning("Ensayos: error de lectura — {Motivo}", error.Message);
        }
        catch (WorkbookWriteException error)
        {
            StatusMessage = "No se pudo escribir el libro: " + error.Message;
            Log.Warning("Ensayos: error de escritura — {Motivo}", error.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnConsolidatedSheetChanged(string value) => ResetReview();

    partial void OnPlanillaSheetChanged(string value) => ResetReview();

    private void ResetReview()
    {
        _plan = null;
        _target = null;
        CanWrite = false;
        HasReport = false;
        Report = string.Empty;
    }
}
