using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// S166 (spec 0.61): el aviso ámbar de la tarjeta del correo y el botón de reingreso con la cuenta configurada.
/// El aviso aparece cuando la cuenta registrada de la sesión del perfil propio no es la configurada (S166 en la
/// comprobación) y no bloquea nada: dice qué pasó, qué va a pasar en la próxima corrida y qué se puede hacer
/// ahora. La ayuda de la tarjeta dice la regla de uso y por qué no sirve una ventana de incógnito.
/// </summary>
public sealed partial class ConnectionTargetViewModel
{
    /// <summary>Título del aviso ámbar: el correo configurado cambió y la sesión registrada es de otra cuenta.</summary>
    public const string RenewNoticeTitle =
        "Cambiaste el correo de envío: la sesión de Outlook es de otra cuenta.";

    /// <summary>Qué va a pasar y qué se puede hacer ya.</summary>
    public const string RenewNoticeBody =
        "Al iniciar la próxima corrida se abrirá Edge para que inicies sesión con el correo nuevo, " +
        "o puedes pulsar «Iniciar sesión de nuevo con la cuenta configurada» ahora.";

    /// <summary>La honestidad de la regla: sin reingreso no hay garantía del remitente.</summary>
    public const string RenewNoticeWarning =
        "Mientras no se vuelva a entrar con el correo configurado, la aplicación no puede garantizar " +
        "que el envío salga desde ese correo.";

    /// <summary>Texto del botón de reingreso.</summary>
    public const string RenewButtonLabel = "Iniciar sesión de nuevo con la cuenta configurada";

    /// <summary>La regla de uso, siempre a la vista en la tarjeta del correo.</summary>
    public const string RenewHint =
        "La cuenta con la que se inicia sesión en el perfil de Edge de la aplicación es la que usa para enviar. " +
        "Si cambias el correo de envío, la próxima corrida abrirá Edge para iniciar sesión con el correo nuevo. " +
        "Cuando se abra la ventana de Edge, completa el ingreso hasta que veas el buzón de esa cuenta: si Microsoft " +
        "ofrece crear una llave de acceso o un paso extra, omítelo o cancélalo, y no cierres la ventana antes de " +
        "llegar al buzón; la aplicación detecta el ingreso cuando la página ya es el buzón. " +
        "El idioma de Outlook debe ser español o inglés: con otro idioma la aplicación no puede comprobar la cuenta. " +
        "No se usa una ventana de incógnito: ahí la sesión no se conserva y habría que autenticarse con la clave " +
        "y la verificación en dos pasos en cada corrida.";

    /// <summary>La acción de reingreso; nula en la tarjeta de los archivos y en las pruebas sin servicio.</summary>
    private readonly Func<Task>? _renew;

    private bool _isRenewing;

    [ObservableProperty]
    private bool _showsSessionRenewalNotice;

    /// <summary>El texto completo del aviso ámbar, con la regla honesta incluida.</summary>
    public string SessionRenewalNoticeText => $"{RenewNoticeTitle} {RenewNoticeBody} {RenewNoticeWarning}";

    /// <summary>Texto visible del botón de reingreso.</summary>
    public string RenewButtonText => RenewButtonLabel;

    /// <summary>La regla de uso y la explicación de por qué incógnito no sirve.</summary>
    public string RenewHintText => RenewHint;

    /// <summary>Verdadero sólo en la tarjeta del correo con el servicio de reingreso disponible.</summary>
    public bool HasRenewAction => _renew is not null;

    /// <summary>Botón «Iniciar sesión de nuevo con la cuenta configurada».</summary>
    public IAsyncRelayCommand RenewCommand { get; }

    private bool CanRenew => HasRenewAction && !_isRenewing;

    /// <summary>
    /// Descarta la sesión guardada y vuelve a entrar con la cuenta configurada. El botón queda deshabilitado
    /// mientras dura: la renovación puede abrir Edge y esperar la verificación en dos pasos, sin tope de tiempo.
    /// </summary>
    private async Task RenewSessionAsync()
    {
        if (_renew is null || _isRenewing)
        {
            return;
        }

        _isRenewing = true;
        RenewCommand.NotifyCanExecuteChanged();

        try
        {
            await _renew().ConfigureAwait(true);
        }
        finally
        {
            _isRenewing = false;
            RenewCommand.NotifyCanExecuteChanged();
        }
    }
}
