using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Sección «Carpeta de PDFs de salida» (S34, S41 y §2.9.1): la carpeta donde quedan los PDF de cada
/// jubilado. Es el campo opcional que el analista pidió ver en amarillo, porque el primer proceso —leer la
/// BASE y completar la PLANILLA— corre sin él.
/// </summary>
/// <remarks>
/// Usa la clave ya registrada <c>Output.Folder</c>; no se inventó ninguna clave nueva. Vacía es un valor
/// aceptable y no bloquea INICIAR; con un valor escrito se comprueba que exista y que se pueda escribir.
/// </remarks>
public sealed class OutputSettingsViewModel : SettingsSectionViewModel
{
    private readonly IAppConfigurationStore _configurationStore;

    public OutputSettingsViewModel(IAppConfigurationStore configurationStore, TimeSpan? minimumIndicatorDuration = null)
        : base("Carpeta de PDFs de salida", minimumIndicatorDuration)
    {
        ArgumentNullException.ThrowIfNull(configurationStore);

        _configurationStore = configurationStore;

        Folder = AddField(
            FileRouteValidation.OutputFolderParameter,
            FileRouteValidation.ValidateOutputFolder,
            hint: "Pegá la ruta de la carpeta, por ejemplo C:\\datos\\PDFs. Es opcional.",
            isRequired: false);
    }

    /// <summary>Carpeta de salida de los informes.</summary>
    public ValidatedFieldViewModel Folder { get; }

    public override async Task<ConfigurationStoreOutcome> LoadAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationReadResult<string> read = await _configurationStore
            .ReadTextAsync(AppConfigurationKeys.OutputFolder, cancellationToken)
            .ConfigureAwait(true);

        if (!read.Succeeded)
        {
            return read.Outcome;
        }

        Folder.Value = read.Value ?? string.Empty;

        return ConfigurationStoreOutcome.Succeeded;
    }

    public override Task<ConfigurationWriteResult> SaveAsync(CancellationToken cancellationToken = default) =>
        _configurationStore.WriteTextAsync(AppConfigurationKeys.OutputFolder, Folder.Value, cancellationToken);
}
