namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Confirmación modal de la interfaz (§2.9.2 r12). Existe como contrato para que la lógica de la pantalla
/// decida <b>qué</b> preguntar y el analista responda; la implementación concreta vive en Presentation y
/// las pruebas usan una falsa, sin abrir ventanas.
/// </summary>
public interface IConfirmationDialog
{
    /// <summary>Muestra un aviso modal con dos acciones y devuelve verdadero si el analista confirma.</summary>
    /// <param name="title">Título breve del aviso.</param>
    /// <param name="message">Texto completo de la advertencia.</param>
    /// <returns>Verdadero cuando el analista confirma; falso cuando cancela.</returns>
    bool Confirm(string title, string message);

    /// <summary>
    /// Muestra un aviso modal de dos acciones cuyos textos dicen exactamente qué hace cada una (§2.27, último
    /// párrafo de la spec 0.29). El valor por omisión conserva el comportamiento de las implementaciones que no
    /// necesitan etiquetas propias.
    /// </summary>
    /// <param name="title">Título breve del aviso.</param>
    /// <param name="message">Texto completo de la advertencia.</param>
    /// <param name="confirmLabel">Texto del botón que confirma.</param>
    /// <param name="declineLabel">Texto del botón que rechaza.</param>
    /// <returns>Verdadero cuando el analista confirma; falso cuando rechaza.</returns>
    bool Confirm(string title, string message, string confirmLabel, string declineLabel) =>
        Confirm(title, message);

    /// <summary>
    /// Muestra un aviso modal informativo con una sola acción de aceptación. No devuelve nada porque no
    /// decide: sirve para contar algo y el analista sólo lo cierra (S46).
    /// </summary>
    /// <param name="title">Título breve del aviso.</param>
    /// <param name="message">Texto completo del aviso.</param>
    void Acknowledge(string title, string message);
}
