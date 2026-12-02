namespace FonPrebel.Application.Interfaces;

/// <summary>
/// §2.24 (spec 0.25): lo que hay que saber **antes de habilitar el play**. Dos preguntas y una sola respuesta,
/// para que la pantalla no decida por su cuenta si puede empezar.
/// </summary>
/// <remarks>
/// <para>
/// «Si un archivo está abierto, el play no se habilita»: los dos insumos tienen que poder escribirse. La
/// comprobación es la misma que ya usa el motor de Excel antes de respaldar y escribir —abrir en exclusiva y
/// cerrar de inmediato—, así que no hay dos maneras de preguntar si un libro está tomado.
/// </para>
/// <para>
/// «La PLANILLA tiene que llegar vacía en las dos columnas que se llenan»: si sus celdas de póliza ya traen un
/// importe, la pantalla avisa antes de empezar, porque el sistema no reemplaza lo establecido.
/// </para>
/// </remarks>
public interface IStartReadinessProbe
{
    /// <summary>
    /// Revisa los dos insumos. No escribe, no corrige y no decide: devuelve lo que encontró para que la pantalla lo
    /// diga. Puede lanzar si el disco falla; la pantalla trata la falta de respuesta como «no se pudo comprobar».
    /// </summary>
    StartReadiness Inspect(StartReadinessRequest request);
}

/// <summary>Las rutas y la hoja con las que se comprueba si el proceso puede empezar.</summary>
/// <param name="BasePath">Ruta completa de la BASE; vacía cuando todavía no está configurada.</param>
/// <param name="PlanillaPath">Ruta completa de la PLANILLA; vacía cuando todavía no está configurada.</param>
/// <param name="PlanillaSheet">Hoja elegida de la PLANILLA, la que se leería para llenarla.</param>
public sealed record StartReadinessRequest(string? BasePath, string? PlanillaPath, string? PlanillaSheet);

/// <summary>
/// Lo que la comprobación encontró: los insumos que otro programa tiene tomados y las filas de póliza de la
/// PLANILLA que ya traen un importe escrito en las columnas que el sistema llena.
/// </summary>
/// <param name="LockedInputs">Insumos que no se pueden escribir ahora mismo, con su nombre para la alerta.</param>
/// <param name="FilledPolicyRows">Filas de póliza con un importe ya escrito en la cuota o en el total.</param>
public sealed record StartReadiness(IReadOnlyList<LockedInput> LockedInputs, int FilledPolicyRows)
{
    /// <summary>Sin hallazgos: el play puede habilitarse y la PLANILLA no tiene aviso pendiente.</summary>
    public static StartReadiness Clear { get; } = new([], 0);

    /// <summary>Ningún insumo tomado: el play puede habilitarse.</summary>
    public bool CanStart => LockedInputs.Count == 0;

    /// <summary>La PLANILLA llega con valores escritos en las celdas de las pólizas.</summary>
    public bool HasFilledPolicyCells => FilledPolicyRows > 0;
}

/// <summary>
/// Uno de los dos insumos que otro programa tiene abierto: cuál es y el nombre del archivo que hay que cerrar.
/// </summary>
/// <param name="Kind">La BASE o la PLANILLA.</param>
/// <param name="FileName">Nombre del archivo, sin la ruta: es lo que el analista reconoce en pantalla.</param>
public sealed record LockedInput(StartInputKind Kind, string FileName);

/// <summary>Los dos insumos del proceso de este mes, para nombrarlos en la alerta sin escribir una lista a mano.</summary>
public enum StartInputKind
{
    /// <summary>El consolidado de entrada, que la pantalla nombra «la BASE».</summary>
    Base,

    /// <summary>La hoja que el proceso completa, que la pantalla nombra «la PLANILLA».</summary>
    Planilla,
}
