using System.Windows;
using System.Windows.Controls;

namespace FonPrebel.Presentation.Dialogs;

/// <summary>
/// Modal de dos acciones cuyos textos dicen exactamente qué hacen (§2.27, spec 0.29): el cuadro de mensaje de
/// WPF sólo sabe decir «Sí» y «No», y dos etiquetas que no explican la decisión dejan al analista eligiendo a
/// ciegas entre dos palabras que suenan igual.
/// </summary>
public sealed class ConfirmationWindow : Window
{
    public ConfirmationWindow(string title, string message, string confirmLabel, string declineLabel)
    {
        Title = title;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        MinWidth = 420;
        MaxWidth = 560;

        Content = BuildContent(message, confirmLabel, declineLabel);
    }

    private static UIElement BuildContent(string message, string confirmLabel, string declineLabel)
    {
        StackPanel content = new() { Margin = new Thickness(24) };

        content.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 500,
            FontSize = 13,
        });

        StackPanel actions = new()
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0),
        };

        actions.Children.Add(CreateButton(declineLabel, confirms: false));
        actions.Children.Add(CreateButton(confirmLabel, confirms: true));

        content.Children.Add(actions);

        return content;
    }

    private static Button CreateButton(string label, bool confirms)
    {
        Button button = new()
        {
            Content = label,
            MinWidth = 130,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(8, 0, 0, 0),
            IsDefault = confirms,
            IsCancel = !confirms,
        };

        button.Click += (_, _) =>
        {
            if (Window.GetWindow(button) is { } window)
            {
                window.DialogResult = confirms;
            }
        };

        return button;
    }
}
