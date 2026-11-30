namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// A92: la única decisión de qué fuente alimenta las cinco fases de la pantalla —el anillo, la barra general y
/// la tarjeta del detalle—. Con una corrida viva gana el avance vivo; con un lote cargado y nada corriendo gana
/// el estado guardado de las fases. No hay una tercera mezcla ni cuatro enlaces decidiendo por su cuenta.
/// </summary>
/// <remarks>
/// La derivación se escribe en el mismo <see cref="Execution.RunProgress"/> que ya leen el anillo y la barra, así
/// que una sola llamada alcanza para que las tres vistas digan lo mismo. Mientras la corrida vive, no se toca:
/// sus subprocesos se cierran con lo que la aplicación hace de verdad.
/// </remarks>
public sealed partial class ExecutionViewModel
{
    /// <summary>
    /// Aplica la fuente que corresponde al momento. Con el proceso detenido reconstruye las cinco fases desde la
    /// última ejecución leída; con la corrida viva no hace nada, porque el avance vivo ya es la verdad.
    /// </summary>
    private void ApplyProgressSource()
    {
        if (IsRunning)
        {
            return;
        }

        RunProgress.ShowPersistedRun(_lastExecution);
    }
}
