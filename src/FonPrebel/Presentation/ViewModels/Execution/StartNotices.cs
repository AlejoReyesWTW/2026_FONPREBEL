using FonPrebel.Application.Interfaces;

namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// §2.24 (spec 0.25): los dos avisos que el analista lee **antes de empezar** —el insumo que hay que cerrar y la
/// PLANILLA que tiene que llegar vacía—. Texto corto, en español llano y en tuteo colombiano: dice qué pasa, cuál
/// archivo es y qué hacer.
/// </summary>
/// <remarks>
/// Vive aparte de <c>ExecutionNotices.cs</c> para que los dos avisos previos al arranque se lean juntos y ese
/// archivo no crezca contra el tope de S2.
/// </remarks>
internal static class StartNotices
{
    /// <summary>Título de la alerta cuando un insumo está tomado por otro programa.</summary>
    internal const string LockedTitle = "No puedes empezar todavía";

    /// <summary>
    /// El aviso cuando la comprobación no pudo responder: no se afirma que los archivos estén tomados ni que estén
    /// libres. El play queda inactivo igual, porque habilitar sin haber comprobado es prometer lo que no se sabe.
    /// </summary>
    internal const string Unverifiable =
        "No se pudo comprobar si la BASE y la PLANILLA se pueden escribir. Cierra las dos y vuelve a intentarlo.";

    /// <summary>Título de la alerta cuando la PLANILLA llega con importes en las celdas de las pólizas.</summary>
    internal const string FilledPolicyCellsTitle = "Revisa la PLANILLA antes de empezar";

    /// <summary>Cómo se nombra cada insumo en las dos alertas.</summary>
    internal static string InputLabel(StartInputKind kind) => kind == StartInputKind.Base ? "la BASE" : "la PLANILLA";

    /// <summary>
    /// La alerta del archivo tomado: nombra cuál de los dos es, con el nombre del archivo, y qué hacer. Es lo que
    /// explica por qué el play está inactivo.
    /// </summary>
    internal static string LockedInputs(IReadOnlyList<LockedInput> locked)
    {
        ArgumentNullException.ThrowIfNull(locked);

        if (locked.Count == 0)
        {
            return string.Empty;
        }

        string names = locked.Count == 1
            ? $"{InputLabel(locked[0].Kind)} «{locked[0].FileName}» está abierta"
            : string.Join(" y ", locked.Select(input => $"{InputLabel(input.Kind)} «{input.FileName}»"));

        string verb = locked.Count == 1 ? "Ciérrala" : "Ciérralas";

        return $"{names} en otro programa. {verb} y vuelve a intentarlo: el sistema no puede escribir en un " +
               "archivo que está tomado por otro programa.";
    }

    /// <summary>
    /// La alerta de la PLANILLA llena: dice cuántas filas de póliza ya traen importe, cuáles son las dos columnas
    /// que tienen que quedar vacías y por qué —el sistema no reemplaza lo establecido y no puede calcular los
    /// totales con esas celdas llenas—.
    /// </summary>
    internal static string FilledPolicyCells(int policyRows)
    {
        string count = policyRows == 1
            ? "1 fila de póliza ya trae un importe escrito"
            : $"{policyRows} filas de póliza ya traen un importe escrito";

        return $"La PLANILLA tiene valores que no deberían estar: {count} en CUOTA MENSUAL o en TOTAL MENSUAL " +
               "POLIZA. Vacía esas dos columnas en las filas de póliza antes de empezar: el sistema no reemplaza " +
               "los valores que ya están establecidos y, con las celdas llenas, no puede calcular los totales.";
    }
}
