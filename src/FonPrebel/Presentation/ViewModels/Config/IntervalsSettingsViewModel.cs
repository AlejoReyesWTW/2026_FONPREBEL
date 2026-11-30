using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Sección de intervalos (§1.3 del diseño de configuración, S38): el intervalo de verificación trae el único
/// valor que el spec confirma (2 minutos); no tiene más campos.
/// </summary>
/// <remarks>
/// A42 (S35) retiró el umbral de conexión lenta y los dos contadores de trabajadores, tanto de la pantalla
/// como de las claves registradas. S42 (A50) deja el único requisito inicial en las dos rutas de los libros:
/// el intervalo llega sembrado con los 2 minutos que el spec confirma, así que no cierra INICIAR.
/// </remarks>
public sealed class IntervalsSettingsViewModel : SettingsSectionViewModel
{
    private readonly IAppConfigurationStore _configurationStore;

    public IntervalsSettingsViewModel(IAppConfigurationStore configurationStore, TimeSpan? minimumIndicatorDuration = null)
        : base("Intervalos y concurrencia", minimumIndicatorDuration)
    {
        ArgumentNullException.ThrowIfNull(configurationStore);

        _configurationStore = configurationStore;

        AutoCheckMinutes = AddField(
            ConcurrencySettingsValidation.AutoCheckParameter,
            ConcurrencySettingsValidation.ValidateAutoCheckMinutes,
            hint: "En minutos. Por ejemplo: 2",
            isRequired: false);
    }

    /// <summary>Intervalo de verificación automática, en minutos.</summary>
    public ValidatedFieldViewModel AutoCheckMinutes { get; }

    public override async Task<ConfigurationStoreOutcome> LoadAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationIntResult result = await _configurationStore
            .ReadIntAsync(AppConfigurationKeys.AutoCheckMinutes, cancellationToken)
            .ConfigureAwait(true);

        if (!result.Succeeded)
        {
            return result.Outcome;
        }

        AutoCheckMinutes.Value = ToText(result);

        return ConfigurationStoreOutcome.Succeeded;
    }

    public override async Task<ConfigurationWriteResult> SaveAsync(CancellationToken cancellationToken = default)
    {
        // §2.9.2 r16: el parámetro pendiente se guarda nulo y no impide guardar el resto.
        if (!TryReadPendingNumber(AutoCheckMinutes, out int? minutes))
        {
            return ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.InvalidValue);
        }

        return await _configurationStore
            .WriteIntAsync(AppConfigurationKeys.AutoCheckMinutes, minutes, cancellationToken)
            .ConfigureAwait(true);
    }
}
