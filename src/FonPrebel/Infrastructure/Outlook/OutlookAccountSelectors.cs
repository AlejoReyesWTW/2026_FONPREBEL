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
    // cuenta); los data-automationid son los del mismo control en el Outlook web nuevo, y los aria-label
    // cubren el botón de cuenta en español y en inglés.
    internal static readonly string[] SessionAccountMarkers =
    [
        "#OwaMeControl",
        "[data-automationid=\"owaMeControl\"]",
        "[data-automationid=\"meControl\"]",
        "[data-automationid=\"me-control\"]",
        "[data-automationid=\"meControlButton\"]",
        "[id*=\"OwaMeControl\" i]",
        "button[aria-label*=\"Cuenta\" i]",
        "button[aria-label*=\"Account\" i]",
        "[role=\"button\"][aria-label*=\"Cuenta\" i]",
        "[role=\"button\"][aria-label*=\"Account\" i]",
    ];

    // Campo «De» / «From» del compositor ya abierto: el botón partido del remitente en Outlook web nuevo y el
    // control con la etiqueta del campo en español y en inglés.
    internal static readonly string[] ComposerFromMarkers =
    [
        "[data-automationid=\"fromButton\"]",
        "[data-automationid=\"fromField\"]",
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
