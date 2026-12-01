using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Sección «Carpeta de PDFs de salida» (S34, S41 y §2.9.1): la carpeta donde quedan los PDF de cada
/// jubilado y, junto a ella, la carpeta de los PDFs descartados (§2.28 regla 12).
/// </summary>
/// <remarks>
/// Usa las claves ya registradas <c>Output.Folder</c> y <c>Output.DiscardedFolder</c>. Las dos son opcionales: la
/// de salida porque el primer proceso corre sin ella y la de descartados porque vacía significa
/// <c>Descartados</c> dentro de la carpeta de salida y, si tampoco hay carpeta de salida, dentro de la carpeta
/// local de la aplicación. Con un valor escrito se comprueba que la carpeta exista y se pueda escribir.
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
            hint: "Pega la ruta de la carpeta, por ejemplo C:\\datos\\PDFs. Es opcional.",
            isRequired: false);

        Discarded = AddField(
            FileRouteValidation.DiscardedFolderParameter,
            FileRouteValidation.ValidateDiscardedFolder,
            hint: "Carpeta de los PDFs de una corrida cancelada. Vacía: «Descartados» dentro de la carpeta de salida.",
            isRequired: false);
    }

    /// <summary>Carpeta de salida de los informes.</summary>
    public ValidatedFieldViewModel Folder { get; }

    /// <summary>Carpeta de los PDFs descartados (§2.28 regla 12).</summary>
    public ValidatedFieldViewModel Discarded { get; }

    public override async Task<ConfigurationStoreOutcome> LoadAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationReadResult<string> read = await _configurationStore
            .ReadTextAsync(AppConfigurationKeys.OutputFolder, cancellationToken)
            .ConfigureAwait(true);

        if (!read.Succeeded)
        {
            return read.Outcome;
        }

        ConfigurationReadResult<string> discarded = await _configurationStore
            .ReadTextAsync(AppConfigurationKeys.DiscardedFolder, cancellationToken)
            .ConfigureAwait(true);

        if (!discarded.Succeeded)
        {
            return discarded.Outcome;
        }

        Folder.Value = read.Value ?? string.Empty;
        Discarded.Value = discarded.Value ?? string.Empty;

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

        return await _configurationStore
            .WriteTextAsync(AppConfigurationKeys.DiscardedFolder, Discarded.Value, cancellationToken)
            .ConfigureAwait(true);
    }
}
