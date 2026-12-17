namespace FonPrebel.Infrastructure.Outlook;

/// <summary>
/// §2.30 r7-r18 (spec 0.38, S90/T38): los candidatos de Outlook web para el botón de redactar y los campos del
/// compositor, en español y en inglés. Vive aparte para que las pruebas puedan comprobar que la evidencia real
/// del portátil está cubierta sin abrir Edge.
/// </summary>
internal static partial class OutlookComposerSelectors
{
    // Botón de nuevo mensaje: «New email» (Outlook en inglés, el de la captura), «Nuevo correo electrónico» y
    // los nombres de siempre en inglés y en español. Se prueban ids estables, aria-label, title, role y texto.
    internal static readonly string[] NewMessageButtons =
    [
        "[data-automationid=\"newMessageButton\"]",
        "button[data-automationid=\"newMessageButton\"]",
        "[data-automationid=\"NewMessageButton\"]",
        "[data-automationid=\"composeButton\"]",
        "button[aria-label=\"New email\"]",
        "button[aria-label=\"New message\"]",
        "button[aria-label=\"New mail\"]",
        "button[aria-label=\"Nuevo correo electrónico\"]",
        "button[aria-label=\"Nuevo correo\"]",
        "button[aria-label=\"Nuevo mensaje\"]",
        "button[aria-label=\"Redactar\"]",
        "button[aria-label=\"Compose\"]",
        "[role=\"button\"][aria-label=\"New email\"]",
        "[role=\"button\"][aria-label=\"New message\"]",
        "[role=\"button\"][aria-label=\"New mail\"]",
        "[role=\"button\"][aria-label=\"Nuevo correo electrónico\"]",
        "[role=\"button\"][aria-label=\"Nuevo correo\"]",
        "[role=\"button\"][aria-label=\"Nuevo mensaje\"]",
        "[role=\"button\"][aria-label=\"Redactar\"]",
        "[role=\"button\"][aria-label=\"Compose\"]",
        "[aria-label=\"New email\"]",
        "[aria-label=\"New message\"]",
        "[aria-label=\"New mail\"]",
        "[aria-label=\"Nuevo correo electrónico\"]",
        "[aria-label=\"Nuevo correo\"]",
        "[aria-label=\"Nuevo mensaje\"]",
        "[aria-label=\"Redactar\"]",
        "[aria-label=\"Compose\"]",
        "[title=\"New email\"]",
        "[title=\"Nuevo correo electrónico\"]",
        "button:has-text(\"New email\")",
        "button:has-text(\"New message\")",
        "button:has-text(\"New mail\")",
        "button:has-text(\"Nuevo correo electrónico\")",
        "button:has-text(\"Nuevo correo\")",
        "button:has-text(\"Nuevo mensaje\")",
        "button:has-text(\"Redactar\")",
        "button:has-text(\"Compose\")",
        "[role=\"button\"]:has-text(\"New email\")",
        "[role=\"button\"]:has-text(\"Nuevo correo electrónico\")",
        "[role=\"button\"]:has-text(\"Redactar\")",
    ];

    // Campo «Para» / «To»: además de las etiquetas conocidas, en el Outlook real la línea editable está a la
    // derecha del botón visible «To» / «Para»; el XPath busca el primer campo editable que sigue al botón sin
    // caer en el cuerpo, la firma ni la búsqueda.
    internal static readonly string[] ToFields =
    [
        "input[aria-label=\"Para\"]",
        "input[aria-label=\"To\"]",
        "input[placeholder=\"Para\"]",
        "input[placeholder=\"To\"]",
        "input[name=\"to\"]",
        "[role=\"combobox\"][aria-label=\"To\"]",
        "[role=\"combobox\"][aria-label=\"Para\"]",
        "[role=\"textbox\"][aria-label=\"To\"]",
        "[role=\"textbox\"][aria-label=\"Para\"]",
        "[contenteditable=\"true\"][aria-label=\"To\"]",
        "[contenteditable=\"true\"][aria-label=\"Para\"]",
        "[aria-label=\"Para\"] input",
        "[aria-label=\"To\"] input",
        "[aria-label=\"To\"] [contenteditable=\"true\"]",
        "[aria-label=\"Para\"] [contenteditable=\"true\"]",
        "[data-automationid=\"toField\"] input",
        "[data-automationid=\"toField\"] [contenteditable=\"true\"]",
        "[data-automationid=\"toField\"] [role=\"textbox\"]",
        "[data-automationid=\"toField\"] [role=\"combobox\"]",
        FollowingEditableAfterButton(["To", "Para"]),
    ];

    // Botón que muestra el campo Cc en el compositor: «Cc», «Copia» o «Mostrar Cc» / «Show Cc».
    internal static readonly string[] CcButtons =
    [
        "[data-automationid=\"ccButton\"]",
        "[data-automationid=\"showCcButton\"]",
        "button[aria-label=\"Cc\"]",
        "button[aria-label=\"Copia\"]",
        "button[aria-label=\"Mostrar Cc\"]",
        "button[aria-label=\"Mostrar copia\"]",
        "button[aria-label=\"Show Cc\"]",
        "button[aria-label=\"Show copy\"]",
        "[role=\"button\"][aria-label=\"Cc\"]",
        "[role=\"button\"][aria-label=\"Copia\"]",
        "[role=\"button\"][aria-label=\"Mostrar Cc\"]",
        "[role=\"button\"][aria-label=\"Show Cc\"]",
        "[aria-label=\"Cc\"]",
        "[aria-label=\"Copia\"]",
        "button:has-text(\"Cc\")",
        "button:has-text(\"Copia\")",
    ];

    // Campo «Cc» / «Copia»: cuadro editable que aparece al abrir la copia en el compositor, o la línea editable
    // que queda a la derecha del botón visible «Cc» / «Copia».
    internal static readonly string[] CcFields =
    [
        "input[aria-label=\"Cc\"]",
        "input[aria-label=\"Copia\"]",
        "input[placeholder=\"Cc\"]",
        "input[placeholder=\"Copia\"]",
        "input[name=\"cc\"]",
        "[role=\"combobox\"][aria-label=\"Cc\"]",
        "[role=\"combobox\"][aria-label=\"Copia\"]",
        "[role=\"textbox\"][aria-label=\"Cc\"]",
        "[role=\"textbox\"][aria-label=\"Copia\"]",
        "[contenteditable=\"true\"][aria-label=\"Cc\"]",
        "[contenteditable=\"true\"][aria-label=\"Copia\"]",
        "[data-automationid=\"ccField\"] input",
        "[data-automationid=\"ccField\"] [contenteditable=\"true\"]",
        "[data-automationid=\"ccInput\"]",
        "[aria-label=\"Cc\"] input",
        "[aria-label=\"Cc\"] [contenteditable=\"true\"]",
        "[aria-label=\"Copia\"] input",
        "[aria-label=\"Copia\"] [contenteditable=\"true\"]",
        FollowingEditableAfterButton(["Cc", "Copia"]),
    ];

    // Campo «Asunto» / «Subject»: el Outlook en inglés muestra el placeholder real «Add a subject».
    internal static readonly string[] SubjectFields =
    [
        "input[aria-label=\"Asunto\"]",
        "input[aria-label=\"Subject\"]",
        "input[aria-label=\"Add a subject\"]",
        "input[aria-label=\"Agregar un asunto\"]",
        "input[aria-label=\"Añadir asunto\"]",
        "input[placeholder=\"Asunto\"]",
        "input[placeholder=\"Subject\"]",
        "input[placeholder=\"Add a subject\"]",
        "input[placeholder=\"Agregar un asunto\"]",
        "input[placeholder=\"Añadir asunto\"]",
        "input[placeholder*=\"subject\" i]",
        "input[placeholder*=\"asunto\" i]",
        "[role=\"textbox\"][aria-label=\"Add a subject\"]",
        "[role=\"textbox\"][aria-label=\"Agregar un asunto\"]",
        "[role=\"textbox\"][aria-label=\"Añadir asunto\"]",
        "[contenteditable=\"true\"][aria-label=\"Add a subject\"]",
        "[contenteditable=\"true\"][aria-label=\"Agregar un asunto\"]",
        "[aria-label=\"Add a subject\"]",
        "[aria-label=\"Agregar un asunto\"]",
        "[aria-label=\"Añadir asunto\"]",
        "[data-automationid=\"subjectInput\"]",
        "[data-automationid=\"subject\"] input",
    ];

    // Cuerpo del mensaje: el editor editable del compositor, con etiquetas reales en inglés y español.
    internal static readonly string[] BodyFields =
    [
        "[aria-label=\"Cuerpo del mensaje\"]",
        "[aria-label=\"Message body\"]",
        "[aria-label=\"Body\"]",
        "[aria-label=\"Cuerpo\"]",
        "[role=\"textbox\"][aria-label=\"Message body\"]",
        "[role=\"textbox\"][aria-label=\"Cuerpo del mensaje\"]",
        "[contenteditable=\"true\"][aria-label=\"Message body\"]",
        "[contenteditable=\"true\"][aria-label=\"Cuerpo del mensaje\"]",
        "[data-automationid=\"editor\"]",
        "[data-automationid=\"editor\"] [contenteditable=\"true\"]",
        "[data-automationid=\"messageBody\"]",
        "div[role=\"textbox\"][contenteditable=\"true\"]",
        "div[contenteditable=\"true\"][role=\"textbox\"]",
    ];

    // Botón de adjuntar: se usa cuando el input de archivo no está todavía en la página.
    internal static readonly string[] AttachButtons =
    [
        "[data-automationid=\"attachButton\"]",
        "button[data-automationid=\"attachButton\"]",
        "button[aria-label=\"Adjuntar archivo\"]",
        "button[aria-label=\"Adjuntar archivos\"]",
        "button[aria-label=\"Adjuntar un archivo\"]",
        "button[aria-label=\"Adjuntar\"]",
        "button[aria-label=\"Attach file\"]",
        "button[aria-label=\"Attach files\"]",
        "button[aria-label=\"Attach a file\"]",
        "button[aria-label=\"Attach\"]",
        "[title=\"Adjuntar archivo\"]",
        "[title=\"Adjuntar archivos\"]",
        "[title=\"Attach file\"]",
        "[title=\"Attach files\"]",
        "button:has-text(\"Adjuntar\")",
        "button:has-text(\"Attach\")",
    ];

    // S108/T56: el clip de Outlook web abre un menú («Browse this computer», OneDrive, «Upload and share»…).
    // El adjunto local sale por «Browse this computer» y sus equivalentes en español; nunca por OneDrive.
    internal static readonly string[] AttachMenuBrowseOptions =
    [
        "[role=\"menuitem\"]:text-is(\"Browse this computer\")",
        "[role=\"menuitem\"]:has-text(\"Browse this computer\")",
        "button:has-text(\"Browse this computer\")",
        "[role=\"menuitem\"]:text-is(\"Examinar este equipo\")",
        "[role=\"menuitem\"]:has-text(\"Examinar este equipo\")",
        "button:has-text(\"Examinar este equipo\")",
        "[role=\"menuitem\"]:text-is(\"Buscar en este equipo\")",
        "[role=\"menuitem\"]:has-text(\"Buscar en este equipo\")",
        "button:has-text(\"Buscar en este equipo\")",
    ];

    // Botón «Enviar» / «Send» del compositor: el botón partido real de Outlook web y sus variantes.
    internal static readonly string[] SendButtons =
    [
        "[data-automationid=\"splitButtonPrimaryButton\"]",
        "button[data-automationid=\"splitButtonPrimaryButton\"]",
        "[data-automationid=\"splitButtonPrimaryButton\"] button",
        "[data-automationid=\"sendButton\"]",
        "button[data-automationid=\"sendButton\"]",
        // S108/T56: botón partido real de Outlook web en inglés; el id trae un sufijo aleatorio
        // (splitButton-r2k8__primaryActionButton), así que se ancla al sufijo y a la clase, nunca al botón
        // de menú (fui-SplitButton__menuButton).
        "button[id$=\"__primaryActionButton\"]",
        "button[class*=\"fui-SplitButton__primaryActionButton\"]",
        "button[class*=\"SplitButton__primaryActionButton\"]",
        "button[aria-label=\"Enviar\"]",
        "button[aria-label=\"Send\"]",
        "[role=\"button\"][aria-label=\"Send\"]",
        "[role=\"button\"][aria-label=\"Enviar\"]",
        "[aria-label=\"Send\"]",
        "[aria-label=\"Enviar\"]",
        "[title=\"Send\"]",
        "[title=\"Enviar\"]",
        "button:has-text(\"Enviar\")",
        "button:has-text(\"Send\")",
        "[role=\"button\"]:has-text(\"Send\")",
        "[role=\"button\"]:has-text(\"Enviar\")",
    ];

    // Botón de descartar del compositor: se pulsa antes de devolver un fallo para dejar la bandeja libre.
    internal static readonly string[] DiscardButtons =
    [
        "[data-automationid=\"discardButton\"]",
        "button[data-automationid=\"discardButton\"]",
        "button[aria-label=\"Discard\"]",
        "button[aria-label=\"Descartar\"]",
        "button[aria-label=\"Delete draft\"]",
        "button[aria-label=\"Eliminar borrador\"]",
        "[aria-label=\"Discard\"]",
        "[aria-label=\"Descartar\"]",
        "[title=\"Discard\"]",
        "[title=\"Descartar\"]",
    ];

    // S95/T43: diálogo modal «Please wait to send» / «Espere para enviar» que bloquea Enviar y el cierre.
    internal static readonly string[] WaitToSendMarkers =
    [
        "text=/Please wait to send/i",
        "text=/Attachments are still loading/i",
        "text=/Espere para enviar/i",
        "text=/Espera para enviar/i",
        "text=/Los archivos adjuntos se están cargando/i",
        "text=/Los adjuntos se están cargando/i",
        "[role=\"alertdialog\"]:has-text(\"still loading\")",
    ];

    // Botón OK/Aceptar de ese diálogo modal.
    internal static readonly string[] WaitToSendOkButtons =
    [
        "button:text-is(\"OK\")",
        "button:text-is(\"Ok\")",
        "button:text-is(\"Aceptar\")",
        "[role=\"button\"]:text-is(\"OK\")",
        "[role=\"button\"]:text-is(\"Aceptar\")",
        "button:has-text(\"OK\")",
        "button:has-text(\"Ok\")",
        "button:has-text(\"Aceptar\")",
        "[role=\"button\"]:has-text(\"OK\")",
        "[role=\"button\"]:has-text(\"Aceptar\")",
        "button[aria-label=\"OK\"]",
        "button[aria-label=\"Aceptar\"]",
    ];

    // Diálogo de confirmación al descartar un borrador (ES/EN).
    internal static readonly string[] DiscardDialogMarkers =
    [
        "[role=\"dialog\"]",
        "[role=\"alertdialog\"]",
        "text=/Discard draft/i",
        "text=/Descartar borrador/i",
        "text=/Delete draft/i",
        "text=/Eliminar borrador/i",
        "text=/Are you sure/i",
        "text=/¿Está seguro/i",
        "text=/¿Seguro/i",
    ];

    // Botones de confirmación de descarte: descartar, eliminar, sí, confirmar (ES/EN).
    internal static readonly string[] DiscardConfirmButtons =
    [
        "button:text-is(\"OK\")",
        "button:text-is(\"Ok\")",
        "button:text-is(\"Aceptar\")",
        "[role=\"button\"]:text-is(\"OK\")",
        "[role=\"button\"]:text-is(\"Aceptar\")",
        "button:has-text(\"OK\")",
        "button:has-text(\"Ok\")",
        "button:has-text(\"Aceptar\")",
        "[role=\"button\"]:has-text(\"OK\")",
        "[role=\"button\"]:has-text(\"Aceptar\")",
        "button[aria-label=\"OK\"]",
        "button[aria-label=\"Aceptar\"]",
        "button:has-text(\"Discard\")",
        "button:has-text(\"Descartar\")",
        "button:has-text(\"Delete\")",
        "button:has-text(\"Eliminar\")",
        "button:has-text(\"Sí\")",
        "button:has-text(\"Yes\")",
        "button:has-text(\"Confirm\")",
        "button:has-text(\"Confirmar\")",
        "[role=\"button\"]:has-text(\"Discard\")",
        "[role=\"button\"]:has-text(\"Descartar\")",
    ];

    internal const string FileInputSelector = "input[type=\"file\"]";

    // S96/T44: opciones visibles del desplegable de sugerencias que contienen el correo completo.
    internal static string[] RecipientSuggestionOptions(string email)
    {
        string escaped = email.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

        return
        [
            $"[role=\"listbox\"] [role=\"option\"]:has-text(\"{escaped}\")",
            $"[role=\"option\"]:has-text(\"{escaped}\")",
            $"[role=\"listbox\"] li:has-text(\"{escaped}\")",
            $"[data-automationid*=\"suggest\" i]:has-text(\"{escaped}\")",
        ];
    }

    /// <summary>
    /// XPath que localiza la línea editable a la derecha de un botón visible con la etiqueta indicada, sin
    /// atrapar el cuerpo del mensaje, la firma ni la búsqueda.
    /// </summary>
    private static string FollowingEditableAfterButton(string[] labels)
    {
        string buttonMatches = string.Join(
            " or ",
            labels.Select(label => $"normalize-space(.)=\"{label}\" or @aria-label=\"{label}\" or @title=\"{label}\""));

        return "xpath=//*[(self::button or @role=\"button\") and (" + buttonMatches + ")]"
            + "/following::*[(self::input and not(@type=\"hidden\") and not(@type=\"search\"))"
            + " or self::textarea or @contenteditable=\"true\" or @role=\"textbox\" or @role=\"combobox\"]"
            + "[not(@aria-label=\"Message body\") and not(@aria-label=\"Cuerpo del mensaje\")"
            + " and not(@aria-label=\"Buscar\") and not(@aria-label=\"Search\")"
            + " and not(@role=\"searchbox\") and not(@type=\"search\")"
            + " and not(ancestor::*[@role=\"search\"])"
            + " and not(self::*[@data-automationid=\"editor\"] or ancestor::*[@data-automationid=\"editor\"])][1]";
    }
}
