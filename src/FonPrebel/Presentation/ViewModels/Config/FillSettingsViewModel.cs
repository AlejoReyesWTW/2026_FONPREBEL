using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;
using Serilog;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Sección de lectura de la BASE y llenado de la PLANILLA DE COBROS (§2.9.1 y Anexo H): cada libro tiene su
/// ruta y su hoja; la hoja no se puede elegir hasta que la ruta esté comprobada.
/// </summary>
/// <remarks>
/// S50 (A58): la tarjeta sólo configura. No revisa, no muestra informes y no escribe el libro: cargar las
/// rutas, elegir las hojas y pulsar Guardar es todo lo que hace. El proceso corre desde Ejecución (S51), donde
/// se lee la BASE, se completa la PLANILLA y se pide confirmación antes de escribir.
/// </remarks>
public sealed partial class FillSettingsViewModel : SettingsSectionViewModel
{
    private readonly IAppConfigurationStore _store;
    private readonly IWorkbookReader _reader;

    private Task _pendingSheetReload = Task.CompletedTask;

    // A53 (S47): el desplegable escribe nulo cuando no hay nada seleccionado, así que la hoja se trata
    // como texto que puede faltar en todas sus lecturas.
    [ObservableProperty]
    private string? _consolidatedSheet = string.Empty;

    [ObservableProperty]
    private string? _planillaSheet = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _sheetPromptMessage = string.Empty;

    [ObservableProperty]
    private bool _hasSheetPrompt;

    /// <summary>Cuántas hojas tiene el archivo de la BASE ya cargado (S52).</summary>
    [ObservableProperty]
    private string _consolidatedSheetsText = string.Empty;

    /// <summary>Cuántas hojas tiene el archivo de la PLANILLA ya cargado (S52).</summary>
    [ObservableProperty]
    private string _planillaSheetsText = string.Empty;

    partial void OnConsolidatedSheetsTextChanged(string value) =>
        OnPropertyChanged(nameof(HasConsolidatedSheetsText));

    partial void OnPlanillaSheetsTextChanged(string value) =>
        OnPropertyChanged(nameof(HasPlanillaSheetsText));

    public FillSettingsViewModel(
        IAppConfigurationStore store,
        IWorkbookReader reader,
        TimeSpan? minimumIndicatorDuration = null)
        : base("Lectura de la BASE y completado de la PLANILLA DE COBROS", minimumIndicatorDuration, isExpandedByDefault: true)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(reader);

        _store = store;
        _reader = reader;

        // S36 y §2.9.1: cada libro tiene su ruta y su hoja, con la hoja al frente de su ruta. La hoja se elige
        // de un desplegable **después de validar la ruta**, así que la ruta es un campo validado más, con su
        // indicador y su marca de comprobado.
        ConsolidadoFile = AddField(
            FileRouteValidation.ConsolidadoInputParameter,
            value => ValidateRoute(value, isBase: true),
            hint: "Pega la ruta completa, con el nombre del archivo y su extensión (.xlsx): por ejemplo C:\\datos\\BASE ASEGURADOS 2026.xlsx");

        PlanillaFile = AddField(
            FileRouteValidation.PlanillaInputParameter,
            value => ValidateRoute(value, isBase: false),
            hint: "Pega la ruta completa, con el nombre del archivo y su extensión (.xlsx); por ejemplo C:\\datos\\PLANILLA DE COBROS 2026.xlsx. Este libro se sobrescribe.");

        // S154: al terminar la validación se publica el veredicto del contenido y se recargan las hojas sólo si la
        // ruta cambió. Antes se recargaban siempre, y con la comprobación de contenido una vuelta a validar sin
        // tocar la ruta habría devuelto la hoja elegida a la guardada.
        ConsolidadoFile.ValidationCompleted += (_, _) => OnRouteValidated(isBase: true);
        PlanillaFile.ValidationCompleted += (_, _) => OnRouteValidated(isBase: false);
    }

    /// <summary>Ruta con la que se cargó por última vez la lista de hojas de cada libro.</summary>
    private string? _reloadedConsolidadoPath;

    private string? _reloadedPlanillaPath;

    /// <summary>
    /// S154: publica el veredicto de contenido que dejó la validación y recarga las hojas del libro sólo cuando la
    /// ruta cambió de verdad.
    /// </summary>
    private void OnRouteValidated(bool isBase)
    {
        ApplyRoles(isBase ? _rolesFromConsolidado : _rolesFromPlanilla);

        string path = isBase ? ConsolidadoFile.Value : PlanillaFile.Value;
        string? reloaded = isBase ? _reloadedConsolidadoPath : _reloadedPlanillaPath;

        if (string.Equals(path, reloaded, StringComparison.Ordinal))
        {
            return;
        }

        if (isBase)
        {
            _reloadedConsolidadoPath = path;
            _pendingSheetReload = ReloadConsolidatedSheetsAsync();
        }
        else
        {
            _reloadedPlanillaPath = path;
            _pendingSheetReload = ReloadPlanillaSheetsAsync();
        }
    }

    /// <summary>Campo de la ruta del Consolidado 1.</summary>
    public ValidatedFieldViewModel ConsolidadoFile { get; }

    /// <summary>Campo de la ruta del Consolidado 2.</summary>
    public ValidatedFieldViewModel PlanillaFile { get; }

    /// <summary>Hojas disponibles en el Consolidado 1.</summary>
    public ObservableCollection<string> ConsolidatedSheets { get; } = [];

    /// <summary>Hojas disponibles en el Consolidado 2.</summary>
    public ObservableCollection<string> PlanillaSheets { get; } = [];

    /// <summary>El desplegable del Consolidado 1 sólo se habilita cuando su ruta quedó comprobada.</summary>
    public bool CanPickConsolidatedSheet => ConsolidatedSheets.Count > 0;

    /// <summary>El desplegable del Consolidado 2 sólo se habilita cuando su ruta quedó comprobada.</summary>
    public bool CanPickPlanillaSheet => PlanillaSheets.Count > 0;

    /// <summary>Hay leyenda de hojas cargadas para la BASE.</summary>
    public bool HasConsolidatedSheetsText => ConsolidatedSheetsText.Length > 0;

    /// <summary>Hay leyenda de hojas cargadas para la PLANILLA.</summary>
    public bool HasPlanillaSheetsText => PlanillaSheetsText.Length > 0;

    /// <summary>
    /// Última recarga de hojas disparada por la validación de una ruta. Existe para que la recarga sea
    /// observable sin abrir ventanas ni esperar tiempos fijos.
    /// </summary>
    public Task PendingSheetReload => _pendingSheetReload;

    /// <inheritdoc />
    public override async Task<ConfigurationStoreOutcome> LoadAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationStoreOutcome outcome = ConfigurationStoreOutcome.Succeeded;

        (ValidatedFieldViewModel Field, string Key)[] stored =
        [
            (ConsolidadoFile, AppConfigurationKeys.ConsolidadoPath),
            (PlanillaFile, AppConfigurationKeys.PlanillaPath),
        ];

        foreach ((ValidatedFieldViewModel field, string key) in stored)
        {
            ConfigurationReadResult<string> read = await _store
                .ReadTextAsync(key, cancellationToken)
                .ConfigureAwait(true);

            if (!read.Succeeded)
            {
                outcome = read.Outcome;
                continue;
            }

            field.Value = read.Value ?? string.Empty;
        }

        return outcome;
    }

    /// <inheritdoc />
    public override async Task<ConfigurationWriteResult> SaveAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationWriteResult result = await _store
            .WriteTextAsync(AppConfigurationKeys.ConsolidadoPath, ConsolidadoFile.Value, cancellationToken)
            .ConfigureAwait(true);

        if (!result.Succeeded)
        {
            return result;
        }

        result = await _store
            .WriteTextAsync(AppConfigurationKeys.PlanillaPath, PlanillaFile.Value, cancellationToken)
            .ConfigureAwait(true);

        if (!result.Succeeded)
        {
            return result;
        }

        return await PersistSheetsAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>Publica el resultado de la última recarga de hojas y enciende el indicador mientras trabaja.</summary>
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
        finally
        {
            IsBusy = false;
        }
    }
}
