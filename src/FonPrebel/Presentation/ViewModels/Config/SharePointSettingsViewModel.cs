using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Sección SharePoint (S31 y S35, §2.9 y §2.10.3): reemplaza a la tarjeta «Rutas del servidor de archivos»
/// con los datos de acceso del registro de aplicación de Entra ID.
/// </summary>
/// <remarks>
/// S42 (A50): el tenant ID y el client ID son opcionales en esta etapa. Las rutas todavía son locales y
/// SharePoint se conecta después, así que se muestran en amarillo y no cierran INICIAR. Ninguno tiene valor
/// por defecto: los entrega TI, así que la sección arranca vacía.
/// </remarks>
public sealed class SharePointSettingsViewModel : SettingsSectionViewModel
{
    private readonly IAppConfigurationStore _configurationStore;

    public SharePointSettingsViewModel(IAppConfigurationStore configurationStore, TimeSpan? minimumIndicatorDuration = null)
        : base("SharePoint", minimumIndicatorDuration)
    {
        ArgumentNullException.ThrowIfNull(configurationStore);

        _configurationStore = configurationStore;

        TenantId = AddField(
            SharePointSettingsValidation.TenantIdParameter,
            SharePointSettingsValidation.ValidateTenantId,
            hint: "Lo entrega TI: identifica el directorio.",
            isRequired: false);

        ClientId = AddField(
            SharePointSettingsValidation.ClientIdParameter,
            SharePointSettingsValidation.ValidateClientId,
            hint: "Lo entrega TI: identifica la aplicación.",
            isRequired: false);
    }

    /// <summary>Tenant ID del registro de aplicación.</summary>
    public ValidatedFieldViewModel TenantId { get; }

    /// <summary>Client ID del registro de aplicación.</summary>
    public ValidatedFieldViewModel ClientId { get; }

    public override async Task<ConfigurationStoreOutcome> LoadAsync(CancellationToken cancellationToken = default)
    {
        (string Key, ValidatedFieldViewModel Field)[] values =
        {
            (AppConfigurationKeys.SharePointTenantId, TenantId),
            (AppConfigurationKeys.SharePointClientId, ClientId),
        };

        foreach ((string key, ValidatedFieldViewModel field) in values)
        {
            ConfigurationReadResult<string> read = await _configurationStore
                .ReadTextAsync(key, cancellationToken)
                .ConfigureAwait(true);

            if (!read.Succeeded)
            {
                return read.Outcome;
            }

            field.Value = read.Value ?? string.Empty;
        }

        return ConfigurationStoreOutcome.Succeeded;
    }

    public override async Task<ConfigurationWriteResult> SaveAsync(CancellationToken cancellationToken = default)
    {
        (string Key, ValidatedFieldViewModel Field)[] values =
        {
            (AppConfigurationKeys.SharePointTenantId, TenantId),
            (AppConfigurationKeys.SharePointClientId, ClientId),
        };

        foreach ((string key, ValidatedFieldViewModel field) in values)
        {
            ConfigurationWriteResult result = await _configurationStore
                .WriteTextAsync(key, field.Value, cancellationToken)
                .ConfigureAwait(true);

            if (!result.Succeeded)
            {
                return result;
            }
        }

        return ConfigurationWriteResult.Success;
    }
}
