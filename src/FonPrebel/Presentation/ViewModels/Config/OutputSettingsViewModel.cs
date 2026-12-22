using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Sección «Carpetas de PDFs y Reportes de salida» (S34, S41, S158 y §2.9.1): reúne las <b>rutas de salida</b> de
/// la aplicación —la carpeta donde quedan los PDF de cada jubilado, la de los PDFs descartados y la carpeta donde se
/// guardan los informes de notificaciones—, para que el analista vea de un vistazo las dos rutas de salida: la de
/// los PDF y la de los informes.
/// </summary>
/// <remarks>
/// Usa las claves <c>Output.Folder</c>, <c>Output.ReportsFolder</c> y <c>Output.DiscardedFolder</c>. Las tres son
/// opcionales: la de salida porque el primer proceso corre sin ella —sin ella no se generan PDFs (§2.24.1)—, la de
/// informes porque las fases 1 a 4 corren sin ella —sin ella no se genera el informe de la fase 5 y la pantalla lo
/// avisa—, y la de descartados porque vacía significa <c>Descartados</c> dentro de la carpeta de salida y, si
/// tampoco hay carpeta de salida, dentro de la carpeta local de la aplicación. Con un valor escrito se comprueba que
/// la carpeta exista y se pueda escribir, con el mismo aviso que las demás rutas.
/// </remarks>
public sealed class OutputSettingsViewModel : SettingsSectionViewModel
{
    /// <summary>S158: título visible de la sección, con las dos rutas de salida de la aplicación.</summary>
    public const string SectionTitle = "Carpetas de PDFs y Reportes de salida";

    /// <summary>
    /// S158: aviso de la tarjeta cuando falta la ruta de informes. Dice lo que deja de hacerse, en español llano y
    /// sin datos del negocio.
    /// </summary>
    public const string MissingReportsFolderWarning =
        "Sin la carpeta de informes no se genera el informe de notificaciones.";

    private readonly IAppConfigurationStore _configurationStore;

    public OutputSettingsViewModel(IAppConfigurationStore configurationStore, TimeSpan? minimumIndicatorDuration = null)
        : base(SectionTitle, minimumIndicatorDuration)
    {
        ArgumentNullException.ThrowIfNull(configurationStore);

        _configurationStore = configurationStore;

        Folder = AddField(
            FileRouteValidation.OutputFolderParameter,
            FileRouteValidation.ValidateOutputFolder,
            hint: "Pega la ruta de la carpeta, por ejemplo C:\\datos\\PDFs. Es opcional.",
            isRequired: false);

        Reports = AddField(
            FileRouteValidation.ReportsFolderParameter,
            FileRouteValidation.ValidateReportsFolder,
            hint: "Pega la ruta de la carpeta, por ejemplo C:\\datos\\Informes. Sin ella no se genera el informe de notificaciones.",
            isRequired: false);

        Discarded = AddField(
            FileRouteValidation.DiscardedFolderParameter,
            FileRouteValidation.ValidateDiscardedFolder,
            hint: "Carpeta de los PDFs de una corrida cancelada. Vacía: «Descartados» dentro de la carpeta de salida.",
            isRequired: false);

        Reports.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ValidatedFieldViewModel.Value))
            {
                OnPropertyChanged(nameof(ShowsReportsFolderWarning));
            }
        };
    }

    /// <summary>Carpeta de salida de los PDFs.</summary>
    public ValidatedFieldViewModel Folder { get; }

    /// <summary>Carpeta de los informes de notificaciones de la fase 5 (S158).</summary>
    public ValidatedFieldViewModel Reports { get; }

    /// <summary>Carpeta de los PDFs descartados (§2.28 regla 12).</summary>
    public ValidatedFieldViewModel Discarded { get; }

    /// <summary>
    /// S158: la tarjeta avisa que sin la ruta de informes no se genera el informe. No bloquea el guardado ni el
    /// INICIAR: las fases 1 a 4 corren igual.
    /// </summary>
    public bool ShowsReportsFolderWarning => string.IsNullOrWhiteSpace(Reports.Value);

    /// <summary>Texto del aviso cuando falta la ruta de informes (S158).</summary>
    public string ReportsFolderWarning => MissingReportsFolderWarning;

    public override async Task<ConfigurationStoreOutcome> LoadAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationReadResult<string> read = await _configurationStore
            .ReadTextAsync(AppConfigurationKeys.OutputFolder, cancellationToken)
            .ConfigureAwait(true);

        if (!read.Succeeded)
        {
            return read.Outcome;
        }

        ConfigurationReadResult<string> reports = await _configurationStore
            .ReadTextAsync(AppConfigurationKeys.ReportsFolder, cancellationToken)
            .ConfigureAwait(true);

        if (!reports.Succeeded)
        {
            return reports.Outcome;
        }

        ConfigurationReadResult<string> discarded = await _configurationStore
            .ReadTextAsync(AppConfigurationKeys.DiscardedFolder, cancellationToken)
            .ConfigureAwait(true);

        if (!discarded.Succeeded)
        {
            return discarded.Outcome;
        }

        Folder.Value = read.Value ?? string.Empty;
        Reports.Value = reports.Value ?? string.Empty;
        Discarded.Value = discarded.Value ?? string.Empty;

        OnPropertyChanged(nameof(ShowsReportsFolderWarning));

        return ConfigurationStoreOutcome.Succeeded;
    }

    public override async Task<ConfigurationWriteResult> SaveAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationWriteResult folder = await _configurationStore
            .WriteTextAsync(AppConfigurationKeys.OutputFolder, Folder.Value, cancellationToken)
            .ConfigureAwait(true);

        if (!folder.Succeeded)
        {
            return folder;
        }

        ConfigurationWriteResult reports = await _configurationStore
            .WriteTextAsync(AppConfigurationKeys.ReportsFolder, Reports.Value, cancellationToken)
            .ConfigureAwait(true);

        if (!reports.Succeeded)
        {
            return reports;
        }

        return await _configurationStore
            .WriteTextAsync(AppConfigurationKeys.DiscardedFolder, Discarded.Value, cancellationToken)
            .ConfigureAwait(true);
    }
}
