using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Sección Proxy (§2.9.2 r7-r9). El interruptor decide si el texto se usa: apagado, el campo queda
/// deshabilitado y vacío; encendido, pasa a ser obligatorio. No hay usuario ni contraseña de proxy.
/// </summary>
/// <remarks>
/// S37 (A45): no es una tarjeta propia; sus dos campos se muestran al final de la tarjeta «Correo» y los dos
/// se marcan como opcionales en amarillo (S34). El texto sigue siendo obligatorio mientras el interruptor
/// está encendido, que es la regla de §2.9.2 r7.
/// </remarks>
public sealed partial class ProxySettingsViewModel : SettingsSectionViewModel
{
    private readonly IAppConfigurationStore _configurationStore;

    private bool _storedIsProxyEnabled;

    [ObservableProperty]
    private bool _isProxyEnabled;

    public ProxySettingsViewModel(IAppConfigurationStore configurationStore, TimeSpan? minimumIndicatorDuration = null)
        : base("Proxy", minimumIndicatorDuration)
    {
        ArgumentNullException.ThrowIfNull(configurationStore);

        _configurationStore = configurationStore;

        ProxyText = AddField(
            ProxySettingsValidation.ProxyTextParameter,
            value => ProxySettingsValidation.ValidateText(IsProxyEnabled, value),
            isEnabled: false,
            hint: "Por ejemplo: http://proxy.prebel.com.co:8080",
            isRequired: false);

        // §2.9.2 r7: el texto no es requisito inicial, pero mientras el interruptor esté encendido vuelve a
        // ser obligatorio y el inicio no se abre sin él.
        ProxyText.RequiredWhen = () => IsProxyEnabled;
    }

    /// <summary>Texto del proxy.</summary>
    public ValidatedFieldViewModel ProxyText { get; }

    /// <summary>§2.9.2 r10: el interruptor del proxy también cuenta como cambio.</summary>
    public bool HasProxyChanged => IsProxyEnabled != _storedIsProxyEnabled;

    /// <summary>Fija el valor almacenado del interruptor y el de sus campos.</summary>
    public override void AcceptStoredValues()
    {
        base.AcceptStoredValues();

        _storedIsProxyEnabled = IsProxyEnabled;
        OnPropertyChanged(nameof(HasProxyChanged));
    }

    public override async Task<ConfigurationStoreOutcome> LoadAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationBoolResult enabled = await _configurationStore
            .ReadBoolAsync(AppConfigurationKeys.ProxyEnabled, cancellationToken)
            .ConfigureAwait(true);

        if (!enabled.Succeeded)
        {
            return enabled.Outcome;
        }

        ConfigurationReadResult<string> text = await _configurationStore
            .ReadTextAsync(AppConfigurationKeys.ProxyText, cancellationToken)
            .ConfigureAwait(true);

        if (!text.Succeeded)
        {
            return text.Outcome;
        }

        IsProxyEnabled = enabled.Value ?? false;
        ProxyText.Value = text.Value ?? string.Empty;

        return ConfigurationStoreOutcome.Succeeded;
    }

    public override async Task<ConfigurationWriteResult> SaveAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationWriteResult enabled = await _configurationStore
            .WriteBoolAsync(AppConfigurationKeys.ProxyEnabled, IsProxyEnabled, cancellationToken)
            .ConfigureAwait(true);

        if (!enabled.Succeeded)
        {
            return enabled;
        }

        string? text = IsProxyEnabled ? ProxyText.Value : null;

        return await _configurationStore
            .WriteTextAsync(AppConfigurationKeys.ProxyText, text, cancellationToken)
            .ConfigureAwait(true);
    }

    partial void OnIsProxyEnabledChanged(bool value)
    {
        ProxyText.IsEnabled = value;
        OnPropertyChanged(nameof(HasProxyChanged));

        if (!value)
        {
            // Proxy apagado: el texto queda deshabilitado y vacío (§2.9.2 r7).
            ProxyText.Value = string.Empty;
            return;
        }

        // §2.9.2 r7: encendido, el texto vuelve a ser obligatorio. Cambió la regla, no el valor, así que hay
        // que volver a comprobarlo para que el gate de INICIAR se entere.
        ProxyText.RevalidateOnRuleChange();
    }
}
