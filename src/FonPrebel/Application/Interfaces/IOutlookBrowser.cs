namespace FonPrebel.Application.Interfaces;

/// <summary>
/// §2.30 r1-r4: lo que la ventana de Edge muestra al abrir Outlook web. El motor de sesión (T12) y el envío
/// (T13) miran este estado en vez de conocer selectores: los selectores viven en la implementación con
/// Playwright (<c>Infrastructure/Outlook</c>) y las pruebas usan un doble de esta interfaz.
/// </summary>
public enum OutlookBrowserGate
{
    /// <summary>La sesión ya está iniciada: se ve el buzón y no aparece la pantalla de ingreso.</summary>
    SessionActive = 0,

    /// <summary>Aparece la pantalla de ingreso, con su campo de cuenta.</summary>
    LoginRequired = 1,

    /// <summary>Outlook pide la verificación en dos pasos (código, aplicación o llave).</summary>
    TwoFactorRequired = 2,

    /// <summary>Ni el buzón ni el ingreso: la página todavía no muestra algo reconocible.</summary>
    Unknown = 3,
}

/// <summary>§2.30 r3, r4 y r6: en qué quedó el intento de completar cuenta y contraseña en Edge.</summary>
public enum OutlookSignInOutcome
{
    /// <summary>El ingreso quedó hecho y la sesión está activa en la ventana de Edge.</summary>
    SignedIn = 0,

    /// <summary>Outlook pidió la verificación en dos pasos; la completa el analista en Edge (§2.30 r4).</summary>
    TwoFactorRequired = 1,

    /// <summary>Outlook rechazó el ingreso o no dejó una sesión activa.</summary>
    Rejected = 2,
}

/// <summary>
/// §2.30 r1-r4 (spec 0.31): superficie mínima del navegador que hace la trampilla. La ventana es siempre
/// Microsoft Edge con un perfil propio y persistente; el código nunca ve el código de verificación en dos pasos.
/// </summary>
public interface IOutlookBrowser : IAsyncDisposable
{
    /// <summary>Abre Edge con el perfil de la aplicación y navega a Outlook web.</summary>
    Task OpenAsync(CancellationToken cancellationToken = default);

    /// <summary>Mira la ventana y dice si ya hay sesión, si hay que ingresar o si pide doble factor.</summary>
    Task<OutlookBrowserGate> InspectAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Completa la cuenta y la contraseña guardadas en la pantalla de ingreso y envía el formulario. La
    /// contraseña nunca se registra ni se muestra fuera de la ventana de Edge (§2.10, §2.29 r3).
    /// </summary>
    Task<OutlookSignInOutcome> SignInAsync(
        string account,
        string password,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// §2.30 r4: espera a que el analista complete la verificación en dos pasos y la sesión quede activa.
    /// <b>No tiene tope de tiempo</b>: sólo termina cuando la sesión queda activa (verdadero), cuando Outlook
    /// vuelve a pedir el ingreso (falso) o cuando se cancela la tarea.
    /// </summary>
    Task<bool> WaitForSessionAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// §2.30 r2: el navegador se arma con el perfil propio de la aplicación, que conserva la sesión entre corridas
/// y entre reinicios. El servicio de sesión pide uno nuevo por cada comprobación y lo cierra al terminar.
/// </summary>
public interface IOutlookBrowserFactory
{
    /// <summary>Crea el navegador de una comprobación de sesión; todavía no está abierto.</summary>
    IOutlookBrowser Create();
}
