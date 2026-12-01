using FonPrebel.Application.Interfaces;
using System.IO;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// §2.28 regla 9 en palabras del analista: qué pasó con los PDFs de una corrida cancelada y con la PLANILLA. Dice
/// lo que de verdad se hizo y, cuando algo no se pudo hacer, lo nombra en vez de darlo por hecho.
/// </summary>
/// <remarks>
/// Va aparte de <see cref="ExecutionNotices"/> —que ya está en el límite de S2— y no repite el texto del modal de
/// cancelación, que es otro: el modal avisa antes, esto informa después.
/// </remarks>
internal static class DiscardNotices
{
    /// <summary>Los PDFs de la corrida cancelada se movieron a la carpeta de descartados.</summary>
    internal static string MovedPdfs(int count) =>
        count == 1
            ? "El PDF ya generado se movió a la carpeta de descartados y quedó marcado DESCARTADO: no se envía ningún correo con él."
            : $"Los {count} PDFs ya generados se movieron a la carpeta de descartados y quedaron marcados DESCARTADO: no se envía ningún correo con ellos.";

    /// <summary>La corrida no generó PDFs: no había nada que descartar de la fase 3.</summary>
    internal const string NoPdfsToDiscard =
        "La corrida no había generado ningún PDF, así que no había nada que mover a la carpeta de descartados.";

    /// <summary>La PLANILLA volvió a su ruta y con su nombre original desde el respaldo de esta corrida.</summary>
    internal static string PlanillaRestored(string fileName) =>
        $"La PLANILLA volvió a su ruta y con su nombre original —{fileName}—, con el contenido del respaldo que verificó esta corrida: el archivo quedó como estaba antes de la corrida.";

    /// <summary>La corrida no escribió: no hay respaldo y el original nunca se tocó.</summary>
    internal const string NothingToRestore =
        "La corrida no llegó a escribir la PLANILLA: no hay nada que restaurar y el archivo quedó como estaba.";

    /// <summary>Había respaldo pero la restauración no se pudo completar; el motivo se dice aparte.</summary>
    internal const string RestoreFailed =
        "No se pudo devolver la PLANILLA a su ruta: revisa el motivo y la copia que quedó en la carpeta de descartados.";

    /// <summary>El motivo de lo que no se pudo hacer, tal cual, sin adornarlo ni darlo por hecho.</summary>
    internal static string Pending(IReadOnlyList<string> problems) =>
        $"Quedó pendiente: {string.Join(" ", problems)}";

    /// <summary>El descarte completo, en una frase por idea, para el resultado de la pantalla.</summary>
    internal static string Outcome(BatchDiscardResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        List<string> parts =
        [
            result.MarkedDiscarded == 0 ? NoPdfsToDiscard : MovedPdfs(result.MarkedDiscarded),
            result.Restore switch
            {
                BatchDiscardRestore.Restored => PlanillaRestored(
                    Path.GetFileName(result.RestoredPath ?? string.Empty)),
                BatchDiscardRestore.Failed => RestoreFailed,
                _ => NothingToRestore,
            },
        ];

        if (result.HasProblems)
        {
            parts.Add(Pending(result.Problems));
        }

        return string.Join(" ", parts);
    }

    /// <summary>El descarte no se pudo ni empezar: la pantalla no afirma que los archivos se movieron.</summary>
    internal static string NotDiscarded(string reason) =>
        $"No se pudieron descartar los PDFs de la corrida cancelada: {reason.Trim()} Quedan como estaban y el lote sigue descartado.";
}
