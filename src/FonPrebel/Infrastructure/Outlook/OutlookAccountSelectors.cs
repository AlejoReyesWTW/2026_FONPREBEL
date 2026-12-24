namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// §2.30 r27, r28 y r29 (spec 0.53, S150): los candidatos del DOM real de Outlook web para la cuenta con la que
/// está iniciada la sesión y para el campo «De» del compositor. Vive aparte para que las pruebas puedan
/// comprobar que los candidatos cubren los identificadores reales de Outlook sin abrir Edge.
/// </summary>
/// <remarks>
/// Outlook cambia sus atributos con el idioma y con el flujo de Microsoft, así que cada paso prueba varios
/// candidatos y el primero visible con una dirección legible es el que usa. Si ninguno aplica, la cuenta queda
/// <b>desconocida</b>: nunca se supone la configurada (§2.30 r27 y r29).
/// </remarks>
internal static class OutlookAccountSelectors
{
    // Control de la cuenta en la ventana de Outlook web. #OwaMeControl es el identificador real del control
    // «Me» del Outlook web clásico (nombre y dirección de la cuenta en la barra superior, con su menú de
    // cuenta); los data-automationid son los del mismo control en el Outlook web nuevo, y los aria-label y
    // title cubren el botón de la cuenta en la esquina superior derecha, el menú «Cambiar cuenta» y sus
    // equivalentes en inglés (S166).
    internal static readonly string[] SessionAccountMarkers =
    [
        "#OwaMeControl",
        "[data-automationid=\"owaMeControl\"]",
        "[data-automationid=\"meControl\"]",
        "[data-automationid=\"me-control\"]",
        "[data-automationid=\"meControlButton\"]",
        "[id*=\"OwaMeControl\" i]",
        "[id*=\"MeControl\" i]",
        "[data-automationid*=\"MeControl\" i]",
        "button[aria-label*=\"Cuenta\" i]",
        "button[aria-label*=\"Account\" i]",
        "button[title*=\"Cuenta\" i]",
        "button[title*=\"Account\" i]",
        "[role=\"button\"][aria-label*=\"Cuenta\" i]",
        "[role=\"button\"][aria-label*=\"Account\" i]",
        "[aria-label*=\"Mi cuenta\" i]",
        "[aria-label*=\"My account\" i]",
        "[aria-label*=\"Cambiar cuenta\" i]",
        "[aria-label*=\"Change account\" i]",
        "[aria-label*=\"Administrador de cuentas\" i]",
        "[aria-label*=\"Account manager\" i]",
        "[data-user]",
    ];

    // Menú de la cuenta de Outlook (S180, spec 0.73): el control «mectrl» de Microsoft con el DOM real que
    // capturó el analista. El disparador abre el menú —primero el toggle, luego el botón/ancestro del avatar
    // #mectrl_headerPicture y por último los botones de cuenta genéricos—; dentro, el elemento dedicado
    // #mectrl_currentAccount_secondary muestra el correo completo de la sesión (la elipsis es sólo CSS).
    internal static readonly string[] AccountMenuTriggers =
    [
        "#mectrl_main_toggle",
        "[id*=\"mectrl_main_toggle\" i]",
        "xpath=//*[@id=\"mectrl_headerPicture\"]/ancestor-or-self::*[self::button or @role=\"button\"][1]",
        "button[aria-label*=\"Cuenta\" i]",
        "button[aria-label*=\"Account\" i]",
        "#mectrl_headerPicture",
        "[id*=\"mectrl_headerPicture\" i]",
    ];

    internal static readonly string[] AccountIdentityMarkers =
    [
        "#mectrl_currentAccount_secondary",
        "[id*=\"mectrl_currentAccount_secondary\" i]",
    ];

    // Campo «De» / «From» del compositor ya abierto: el botón partido del remitente en Outlook web nuevo, el
    // control con la etiqueta del campo, y los candidatos estructurales por identificador y por fragmento de
    // automation-id para las variantes que usa el Outlook web nuevo (S166).
    internal static readonly string[] ComposerFromMarkers =
    [
        "[data-automationid=\"fromButton\"]",
        "[data-automationid=\"fromField\"]",
        "[data-automationid*=\"from\" i]",
        "button[id*=\"from\" i]",
        "button[aria-label=\"De\"]",
        "button[aria-label=\"From\"]",
        "[role=\"button\"][aria-label=\"De\"]",
        "[role=\"button\"][aria-label=\"From\"]",
        "[aria-label=\"De\"]",
        "[aria-label=\"From\"]",
        "[title=\"De\"]",
        "[title=\"From\"]",
    ];
}
