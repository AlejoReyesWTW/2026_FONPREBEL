using FonPrebel.Application.Services;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// Textos de la fase 3 —Generación de PDFs— (T1, S12): lo que la pantalla dice cuando la fase se omite
/// (§2.24.1), cuando no se pudo ni empezar, y el avance de los PDFs generados sobre el total (§3, punto 5).
/// </summary>
/// <remarks>
/// Se centralizan acá para que el flujo de la corrida quede enfocado en el estado y la vista no componga
/// mensajes. Ninguno afirma algo que la corrida no haya hecho: sin carpeta no se generó nada, y el número de
/// jubilados sin documento se informa con su cifra real.
/// </remarks>
internal static class PdfNotices
{
    /// <summary>Código con el que queda registrada una fase que no se ejecutó.</summary>
    internal const string OmittedCode = "OMITIDA";

    /// <summary>Motivo guardado en la fase cuando la carpeta de salida no está configurada.</summary>
    internal const string NoOutputFolderReason =
        "No hay carpeta de salida configurada: la fase 3 se omite (§2.24.1)";

    /// <summary>Detalle de la fase cuando no hay carpeta de salida configurada.</summary>
    internal const string NoOutputFolderDetail =
        "Omitida: no hay carpeta de salida configurada en Configuración.";

    /// <summary>Resultado de la corrida cuando la fase 3 se omite por falta de carpeta de salida.</summary>
    internal const string NoOutputFolderOutcome =
        "Fase 3 — omitida: no hay carpeta de salida configurada, así que no se generaron PDFs. " +
        "Carga la carpeta de PDFs en Configuración y vuelve a presionar play.";

    /// <summary>Motivo guardado en la fase cuando la PLANILLA no trae ningún jubilado.</summary>
    internal const string NoRetireesReason = "La PLANILLA no trae jubilados: no hay PDFs que generar";

    /// <summary>Detalle de la fase cuando la PLANILLA no trae ningún jubilado.</summary>
    internal const string NoRetireesDetail = "Omitida: la PLANILLA no trae jubilados.";

    /// <summary>Resultado de la corrida cuando la PLANILLA no trae jubilados.</summary>
    internal const string NoRetireesOutcome =
        "Fase 3 — omitida: la PLANILLA no trae jubilados, así que no hay PDFs que generar.";

    /// <summary>Detalle de la fase cuando la PLANILLA no tiene las columnas que el PDF muestra.</summary>
    internal const string MissingColumnsDetail =
        "No se generó ningún PDF: a la PLANILLA le faltan columnas que el documento muestra. El motivo está en la bitácora.";

    /// <summary>Resultado de la corrida cuando faltan columnas para armar los documentos.</summary>
    internal static string MissingColumnsOutcome(string issues) =>
        $"Fase 3 con error: no se generó ningún PDF. {Sentence(issues)}";

    /// <summary>Detalle de la fase cuando la corrida no tiene un lote donde dejar el resultado.</summary>
    internal const string NoBatchDetail =
        "No se generó ningún PDF: la corrida no tiene un lote registrado donde dejar el resultado de cada jubilado.";

    /// <summary>Resultado de la corrida cuando no hay lote donde registrar el resultado por jubilado.</summary>
    internal const string NoBatchOutcome =
        "Fase 3 con error: no se generó ningún PDF porque la corrida no tiene un lote registrado. " +
        "Revisa el apartado de Logs y vuelve a intentarlo.";

    /// <summary>Detalle de la fase cuando no están las piezas que generan los PDFs.</summary>
    internal const string ToolsMissingDetail =
        "No se generó ningún PDF: faltan las piezas que arman el documento.";

    /// <summary>Resultado de la corrida cuando no están las piezas que generan los PDFs.</summary>
    internal const string ToolsMissingOutcome =
        "Fase 3 con error: no se generó ningún PDF porque faltan las piezas que arman el documento. " +
        "Cierra y abre la aplicación y vuelve a intentarlo.";

    /// <summary>Detalle de la fase cuando la carpeta de salida no se pudo preparar.</summary>
    internal static string FolderFailedDetail(string reason) =>
        $"No se generó ningún PDF: no se pudo preparar la carpeta de salida. {Sentence(reason)}";

    /// <summary>Resultado de la corrida cuando la carpeta de salida no se pudo preparar.</summary>
    internal static string FolderFailedOutcome(string folder, string reason) =>
        $"Fase 3 con error: no se pudo preparar la carpeta de salida {folder}. {Sentence(reason)} " +
        "No se generó ningún PDF.";

    /// <summary>Detalle de la fase cuando no se pudo registrar a los jubilados del lote.</summary>
    internal static string RegistrationFailedDetail(string reason) =>
        $"No se generó ningún PDF: no se pudo registrar a los jubilados del lote. {Sentence(reason)}";

    /// <summary>Resultado de la corrida cuando no se pudo registrar a los jubilados del lote.</summary>
    internal static string RegistrationFailedOutcome(string reason) =>
        $"Fase 3 con error: no se generó ningún PDF porque no se pudo registrar a los jubilados del lote. {Sentence(reason)}";

    /// <summary>Fase 3 cuando todos los jubilados recibieron su documento.</summary>
    internal static string Complete(int generated, string folder) =>
        $"{PdfsProgress(generated, generated)} en {folder}.";

    /// <summary>
    /// §3 Fase 3: la fase se completó porque se generaron todos los PDFs posibles, pero hay jubilados sin
    /// documento. El detalle de la fase dice cuántos quedaron así y dónde está el motivo de cada uno.
    /// </summary>
    internal static string CompleteWithWarning(int generated, string folder, int withoutDocument) =>
        $"{PdfsProgress(generated, generated)} en {folder}. {WithoutDocument(withoutDocument)}: " +
        "el motivo está en el apartado de Logs.";

    /// <summary>
    /// Resultado de la corrida cuando la fase 3 se completó con todos los PDFs posibles y quedaron jubilados sin
    /// documento: la fase es COMPLETADA, no Fallida, y la pantalla informa la cifra (§3 Fase 3).
    /// </summary>
    internal static string CompleteWithWarningOutcome(int generated, string folder, int withoutDocument) =>
        $"Fase 3: {CompleteWithWarning(generated, folder, withoutDocument)}";

    /// <summary>
    /// Fase 3 cuando algún archivo que sí podía generarse no se pudo escribir, y también cuando además quedaron
    /// jubilados sin documento: se informa lo que sí se generó y cuántos quedaron sin generar, como pide §3.
    /// </summary>
    internal static string Incomplete(int generated, int total, int withoutDocument, int failed)
    {
        string detail = $"{PdfsProgress(generated, total)}; {WithoutPhrase(withoutDocument, failed)}.";

        return failed > 0
            ? detail + " El detalle de cada uno está en el apartado de Logs."
            : detail + " El motivo de cada uno está en el apartado de Logs.";
    }

    /// <summary>Detalle de la fase cuando la PLANILLA recién escrita no se puede volver a leer.</summary>
    internal static string ReadFailedDetail(string reason) =>
        $"No se generó ningún PDF: no se pudo releer la PLANILLA escrita. {Sentence(reason)}";

    /// <summary>Resultado de la corrida cuando la PLANILLA recién escrita no se puede volver a leer.</summary>
    internal static string ReadFailedOutcome(string reason) =>
        $"Fase 3 con error: no se pudo releer la PLANILLA que la fase 2 escribió. {Sentence(reason)}";

    /// <summary>Resultado de la corrida cuando la fase 3 terminó con documentos pendientes.</summary>
    internal static string IncompleteOutcome(int generated, int total, int withoutDocument, int failed)
    {
        string missing = WithoutPhrase(withoutDocument, failed);

        return $"Fase 3: {PdfsProgress(generated, total)} en la carpeta de salida. " +
               $"{char.ToUpperInvariant(missing[0])}{missing[1..]}. " +
               "El detalle está en el apartado de Logs.";
    }

    /// <summary>Avance de la fase: los PDFs generados sobre el total, sin símbolos de más (§3, punto 5).</summary>
    internal static string PdfsProgress(int generated, int total) => $"{generated} de {total} PDFs";

    /// <summary>
    /// Línea de la bitácora de incongruencias para el jubilado que se queda sin documento: la PLANILLA, la
    /// cédula, cuántas filas tiene y el motivo (S57).
    /// </summary>
    internal static string WithoutDocumentLine(string planillaSheet, PdfReportWithoutDocument skipped)
    {
        ArgumentNullException.ThrowIfNull(skipped);

        string rows = skipped.Rows == 1 ? "1 fila" : $"{skipped.Rows} filas";

        return $"PLANILLA «{planillaSheet}» cédula {skipped.Cedula} ({rows}): sin PDF — {Continued(skipped.Reason)}";
    }

    /// <summary>«1 jubilado quedó sin documento» o «2 jubilados quedaron sin documento».</summary>
    internal static string WithoutDocument(int count) => count == 1
        ? "1 jubilado quedó sin documento"
        : $"{count} jubilados quedaron sin documento";

    /// <summary>«1 archivo no se pudo escribir» o «2 archivos no se pudieron escribir».</summary>
    internal static string FailedFiles(int count) => count == 1
        ? "1 archivo no se pudo escribir"
        : $"{count} archivos no se pudieron escribir";

    /// <summary>Las dos cifras del cierre en una sola frase, sin nombrar la que no ocurrió.</summary>
    private static string WithoutPhrase(int withoutDocument, int failed)
    {
        if (withoutDocument > 0 && failed > 0)
        {
            return $"{WithoutDocument(withoutDocument)} y {FailedFiles(failed)}";
        }

        return withoutDocument > 0 ? WithoutDocument(withoutDocument) : FailedFiles(failed);
    }

    /// <summary>El motivo como una frase cerrada, para que el aviso no termine sin punto.</summary>
    private static string Sentence(string reason)
    {
        string text = reason.Trim();

        if (text.Length == 0)
        {
            return string.Empty;
        }

        return text.EndsWith('.') ? text : text + ".";
    }

    /// <summary>El motivo en medio de una línea: pasa a minúscula inicial cuando es una frase normal.</summary>
    private static string Continued(string reason)
    {
        string text = reason.Trim();

        if (text.Length == 0)
        {
            return string.Empty;
        }

        return text.Length > 1 && char.IsUpper(text[0]) && char.IsLower(text[1])
            ? char.ToLowerInvariant(text[0]) + text[1..]
            : text;
    }
}
