using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Sección de intervalos (§1.3 del diseño de configuración, S38): el intervalo de verificación trae el único
/// valor que el spec confirma (2 minutos) y, desde S172 (spec 0.66), el interruptor «Verificar la conexión
/// automáticamente», encendido por omisión; apagado, la comprobación automática no ocurre y quedan la manual
/// —el botón «Comprobar conexión»— y la del envío.
/// </summary>
/// <remarks>
/// A42 (S35) retiró el umbral de conexión lenta y los dos contadores de trabajadores, tanto de la pantalla
/// como de las claves registradas. S42 (A50) deja el único requisito inicial en las dos rutas de los libros:
/// el intervalo llega sembrado con los 2 minutos que el spec confirma, así que no cierra INICIAR.
/// <para>
/// S172: el interruptor vive como un campo validado más (<see cref="AutoCheckEnabled"/>, con los valores
/// «true»/«false») para entrar por el mismo camino de siempre de Configuración —seguimiento de cambios del
/// botón Guardar (§2.9.2 r10-r11), guardado, cancelación (r13)—, y <see cref="IsAutoCheckEnabled"/> es su
/// espejo booleano para el <c>ToggleSwitch</c> de la tarjeta.
/// </para>
/// </remarks>
public sealed partial class IntervalsSettingsViewModel : SettingsSectionViewModel
{
    private readonly IAppConfigurationStore _configurationStore;

    /// <summary>El valor guardado del interruptor, con la misma notación de las claves booleanas.</summary>
    private const string EnabledText = "true";

    private const string DisabledText = "false";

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

        // S172: el interruptor de la verificación automática, opcional y con su valor siempre válido.
        AutoCheckEnabled = AddField(
            "Verificar la conexión automáticamente",
            ValidateAutoCheckEnabled,
            hint: "Encendido, la conexión se comprueba automáticamente cada intervalo; apagado, sólo con «Comprobar conexión» y al enviar correos.",
            isRequired: false);
    }

    /// <summary>Intervalo de verificación automática, en minutos.</summary>
    public ValidatedFieldViewModel AutoCheckMinutes { get; }

    /// <summary>S172: el valor del interruptor en su campo de seguimiento de cambios; no se muestra como caja de texto.</summary>
    public ValidatedFieldViewModel AutoCheckEnabled { get; }

    /// <summary>S172: espejo booleano del interruptor para la tarjeta; encendido por omisión (el valor confirmado).</summary>
    public bool IsAutoCheckEnabled
    {
        get => ParseEnabled(AutoCheckEnabled.Value) ?? true;
        set => AutoCheckEnabled.Value = ToText(value);
    }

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

        ConfigurationBoolResult enabled = await _configurationStore
            .ReadBoolAsync(AppConfigurationKeys.AutoCheckEnabled, cancellationToken)
            .ConfigureAwait(true);

        if (!enabled.Succeeded)
        {
            return enabled.Outcome;
        }

        // Sin valor guardado el interruptor queda encendido: es el valor que el spec confirma (S172).
        AutoCheckEnabled.Value = enabled.Value is { } stored ? ToText(stored) : string.Empty;
        OnPropertyChanged(nameof(IsAutoCheckEnabled));

        return ConfigurationStoreOutcome.Succeeded;
    }

    public override async Task<ConfigurationWriteResult> SaveAsync(CancellationToken cancellationToken = default)
    {
        // §2.9.2 r16: el parámetro pendiente se guarda nulo y no impide guardar el resto.
        if (!TryReadPendingNumber(AutoCheckMinutes, out int? minutes))
        {
            return ConfigurationWriteResult.Failed(ConfigurationStoreOutcome.InvalidValue);
        }

        ConfigurationWriteResult minutesWrite = await _configurationStore
            .WriteIntAsync(AppConfigurationKeys.AutoCheckMinutes, minutes, cancellationToken)
            .ConfigureAwait(true);

        if (!minutesWrite.Succeeded)
        {
            return minutesWrite;
        }

        return await _configurationStore
            .WriteBoolAsync(AppConfigurationKeys.AutoCheckEnabled, ParseEnabled(AutoCheckEnabled.Value), cancellationToken)
            .ConfigureAwait(true);
    }

    /// <summary>S172: el campo del interruptor acepta vacío (pendiente) y «true»/«false»; nada más.</summary>
    private static ValidationResult ValidateAutoCheckEnabled(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || ParseEnabled(value) is not null)
        {
            return ValidationResult.Valid;
        }

        return ValidationResult.Invalid(
            "Verificar la conexión automáticamente",
            "El interruptor no admite ese valor: enciéndelo o apágalo.");
    }

    private static bool? ParseEnabled(string? value) => value switch
    {
        EnabledText => true,
        DisabledText => false,
        _ => null,
    };

    private static string ToText(bool value) => value ? EnabledText : DisabledText;
}
