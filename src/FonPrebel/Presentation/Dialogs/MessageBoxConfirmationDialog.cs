using System.Windows;
using FonPrebel.Application.Interfaces;

namespace FonPrebel.Presentation.Dialogs;

/// <summary>
/// Implementación de <see cref="IConfirmationDialog"/> con el cuadro de mensaje de WPF: un aviso modal con
/// las acciones Sí y No, que devuelve verdadero sólo cuando el analista confirma (§2.9.2 r12), y un aviso
/// informativo con una sola acción de aceptación (S46).
/// </summary>
public sealed class MessageBoxConfirmationDialog : IConfirmationDialog
{
    /// <inheritdoc />
    public bool Confirm(string title, string message)
    {
        MessageBoxResult result = MessageBox.Show(
            message,
            title,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }

    /// <inheritdoc />
    public bool Confirm(string title, string message, string confirmLabel, string declineLabel)
    {
        // §2.27, última regla de la spec 0.29: las dos acciones dicen qué hacen. El cuadro de mensaje de WPF no
        // permite cambiar sus etiquetas, así que este caso usa el modal propio.
        ConfirmationWindow window = new(title, message, confirmLabel, declineLabel);
        Window? owner = System.Windows.Application.Current?.MainWindow;

        if (owner is not null && !ReferenceEquals(owner, window))
        {
            window.Owner = owner;
        }

        return window.ShowDialog() == true;
    }

    /// <inheritdoc />
    public void Acknowledge(string title, string message)
    {
        // S46: el aviso sólo informa; una única acción para cerrarlo, sin preguntar nada.
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
