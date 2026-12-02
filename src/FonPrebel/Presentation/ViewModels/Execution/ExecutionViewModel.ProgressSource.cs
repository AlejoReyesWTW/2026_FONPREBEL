namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// A92 y §2.24 (spec 0.25): la única decisión de qué muestra cada fase de la pantalla —el anillo, la barra general,
/// el estado del anillo y la tarjeta del detalle—. Con una corrida viva gana el avance vivo; con un lote cargado y
/// nada corriendo, las fases que la corrida no tocó se leen del estado guardado y las que sí corrió se quedan como
/// quedaron. No hay una tercera mezcla ni cuatro enlaces decidiendo por su cuenta.
/// </summary>
/// <remarks>
/// «El avance no se borra al terminar»: la corrida es la única fuente de lo que ella misma produjo. La foto del
/// lote completa lo que falta, nunca reescribe una fase que corrió: ni la de un lote que ya se cerró —y del que por
/// eso no hay nada que leer— ni la que se leyó al abrir la pantalla.
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>
    /// Aplica la fuente que corresponde al momento. Con el proceso detenido completa desde la última ejecución leída
    /// las fases que la corrida no tocó; con la corrida viva no hace nada, porque el avance vivo ya es la verdad.
    /// </summary>
    private void ApplyProgressSource()
    {
        if (IsRunning)
        {
            return;
        }

        RunProgress.ApplyPersistedRun(_lastExecution);
    }
}
