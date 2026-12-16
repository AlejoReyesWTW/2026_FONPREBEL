namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// Textos de la fase 4 —envío de correos— (T13, §2.30 y §3 Fase 4): la línea de resultado de la fase y el
/// avance de enviados contra disponibles. No afirma un envío sin la confirmación del mecanismo de envío.
/// </summary>
internal static class EmailPhaseNotices
{
    /// <summary>Detalle cuando faltan las piezas del envío de correos.</summary>
    internal const string ToolsMissingDetail =
        "No se envió ningún correo: faltan las piezas del envío de correos.";

    /// <summary>Resultado de la fase 4 cuando faltan las piezas del envío de correos.</summary>
    internal const string ToolsMissingOutcome =
        "Fase 4 con error: no se envió ningún correo porque faltan las piezas del envío. " +
        "Cierra y abre la aplicación y vuelve a intentarlo.";

    /// <summary>Detalle cuando la corrida no tiene un lote donde dejar el estado de cada envío.</summary>
    internal const string NoBatchDetail =
        "No se envió ningún correo: la corrida no tiene un lote registrado donde dejar el estado de cada envío.";

    /// <summary>Resultado de la fase 4 cuando no hay lote donde registrar el estado de cada envío.</summary>
    internal const string NoBatchOutcome =
        "Fase 4 con error: no se envió ningún correo porque la corrida no tiene un lote registrado. " +
        "Revisa el apartado de Logs y vuelve a intentarlo.";

    /// <summary>Fase 4 cuando la sesión de Outlook no se recuperó tras dos intentos (§2.30 r11).</summary>
    internal static string StoppedBySession(int sent, int pending) =>
        $"Envío detenido por sesión vencida: {sent} enviado(s) y {pending} pendiente(s). El lote queda reanudable.";

    /// <summary>
    /// §2.28 r4: leyenda del play cuando la fase 3 está COMPLETADA pero ningún jubilado tiene PDF GENERADO y
    /// correo, así que no hay nada que enviar.
    /// </summary>
    internal const string NoSendableRecipientsLegend =
        "No hay correos por enviar: ningún jubilado tiene su PDF generado y correo.";

    /// <summary>Fase 4 cuando terminó de enviar lo que correspondía.</summary>
    internal static string Completed(int sent, int failed, int available) =>
        $"Correos enviados: {sent} de {available}; fallidos: {failed}.";

    /// <summary>
    /// Fase 4 con un error no esperado. B3: no arrastra el texto de la excepción a la pantalla, a la base ni a la
    /// bitácora; el detalle técnico queda en la bitácora de errores con el tipo.
    /// </summary>
    internal const string UnexpectedOutcome =
        "La fase 4 se detuvo con un error no esperado. Revisa el apartado de Logs y vuelve a intentarlo.";

    /// <summary>
    /// Avance de la fase 4 en palabras, con el ejemplo del spec: «20 de 40 (50%)» agregando que son correos.
    /// </summary>
    internal static string Progress(int sent, int available)
    {
        int percent = available > 0 ? (int)Math.Round(sent * 100.0 / available, MidpointRounding.AwayFromZero) : 0;

        return $"{sent} de {available} correos ({percent}%)";
    }

    /// <summary>Contador visible de la lista de envío: enviados confirmados contra pendientes (§2.30 r10).</summary>
    internal static string Counter(int sent, int pending) =>
        $"{sent} {(sent == 1 ? "enviado" : "enviados")} · " +
        $"{pending} {(pending == 1 ? "pendiente" : "pendientes")}";
}
