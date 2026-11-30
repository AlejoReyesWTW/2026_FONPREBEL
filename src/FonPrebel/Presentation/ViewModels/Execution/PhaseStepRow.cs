namespace FonPrebel.Presentation.ViewModels.Execution;

/// <summary>
/// §2.25.5 / A93: los cinco estados con los que la tarjeta del detalle pinta una fila. Son los del anillo más el
/// omitido, que en el anillo es una parte cerrada en ámbar y en la tarjeta es una fila entera en ámbar.
/// </summary>
public enum PhaseStepState
{
    /// <summary>El paso todavía no empieza: barra vacía en gris.</summary>
    Pending,

    /// <summary>El paso que se está haciendo: barra vacía con la marca de en curso.</summary>
    InProgress,

    /// <summary>El paso terminó: barra llena en el color de la rampa.</summary>
    Closed,

    /// <summary>El paso falló y no cerró nada: barra vacía en el rojo de error.</summary>
    Failed,

    /// <summary>La fase no se ejecutó y el paso quedó cerrado por omisión: barra llena en ámbar.</summary>
    Omitted,
}

/// <summary>
/// §2.25.5 / A93: una fila de la tarjeta del detalle, ya resuelta por el ítem de la fase. La vista no convierte
/// estados ni calcula porcentajes: recibe el nombre del catálogo, el estado y el color listos para pintar.
/// </summary>
/// <param name="Name">El nombre del paso, tal como lo escribe el catálogo del §2.25.1.</param>
/// <param name="State">El estado de la fila, de los cinco del §2.25.5.</param>
/// <param name="BarColor">El color con el que se pinta la barra y su borde.</param>
public sealed record PhaseStepRow(string Name, PhaseStepState State, string BarColor)
{
    /// <summary>
    /// §2.25.5: un subproceso es atómico, así que su barra está llena cuando está cerrado o cerrado por omisión
    /// y vacía en cualquier otro estado. No hay medios pasos.
    /// </summary>
    public bool IsBarFull => State is PhaseStepState.Closed or PhaseStepState.Omitted;

    /// <summary>El porcentaje de la fila, por la misma regla de tres del anillo: 100 o 0, nunca un medio.</summary>
    public int Percent => PhaseProgress.PercentOf(IsBarFull ? 1 : 0, 1);

    /// <summary>El porcentaje de la fila con el símbolo y el espacio duro de la casa: "100 %" o "0 %".</summary>
    public string PercentText => ExecutionLabels.Percentage(Percent);

    /// <summary>La marca de en curso sólo la lleva el paso que se está haciendo.</summary>
    public bool ShowsProgressMark => State == PhaseStepState.InProgress;

    /// <summary>El estado en palabras: el color nunca es la única señal.</summary>
    public string StateLabel => ExecutionLabels.StepStateLabel(State);
}
