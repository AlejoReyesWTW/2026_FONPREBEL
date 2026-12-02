using System.Globalization;
using FonPrebel.Infrastructure.FileStorage;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// El modal que pide confirmación antes de vaciar una bitácora (§2.29, spec 0.30, regla 4): dice cuál es el
/// archivo, de qué día y **cuántas líneas se van a perder**, y sus dos botones dicen qué hacen.
/// </summary>
/// <remarks>
/// El conteo es el del archivo completo, no el de las líneas que alcanza a mostrar el panel: lo que se pierde al
/// vaciar es el día entero. El texto va acá y no en el ViewModel para que la vista no componga mensajes y para
/// poder leerlo entero en un solo lugar.
/// </remarks>
internal static class LogsClearNotice
{
    /// <summary>Título del modal.</summary>
    internal const string Title = "Vaciar la bitácora";

    /// <summary>Botón que confirma el vaciado: dice lo que hace.</summary>
    internal const string ConfirmLabel = "Sí, vaciarla";

    /// <summary>Botón que lo evita: dice lo que hace, y no repite la palabra «cancelar».</summary>
    internal const string DeclineLabel = "No, dejarla";

    /// <summary>
    /// El aviso completo: qué archivo, de qué día, cuántas líneas se pierden y qué no vuelve. Con cero líneas lo
    /// dice igual, para que el analista no confirme a ciegas.
    /// </summary>
    internal static string Message(LogFileLocation file, DateOnly day, int lines) =>
        $"Se van a perder {Lines(lines)} de {file.Name} del día " +
        $"{day.ToString(AppPaths.DayFolderFormat, CultureInfo.InvariantCulture)}.\n\n" +
        "Lo borrado no vuelve: el archivo queda en cero y la aplicación no lo rehace.\n\n" +
        "¿Vaciar esta bitácora?";

    /// <summary>Cantidad de líneas en palabras, sin leer «1 líneas».</summary>
    private static string Lines(int count) => count == 1 ? "1 línea" : $"{count} líneas";
}
