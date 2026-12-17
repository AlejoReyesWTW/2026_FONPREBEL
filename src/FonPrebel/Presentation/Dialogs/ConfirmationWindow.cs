using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FonPrebel.Presentation.Dialogs;

/// <summary>
/// Modal de dos acciones cuyos textos dicen exactamente qué hacen (§2.27, spec 0.29): el cuadro de mensaje de
/// WPF sólo sabe decir «Sí» y «No», y dos etiquetas que no explican la decisión dejan al analista eligiendo a
/// ciegas entre dos palabras que suenan igual.
/// </summary>
public sealed class ConfirmationWindow : Window
{
    private const double DialogMaxHeight = 560;
    private const double ActionsAndChromeHeight = 120;

    public ConfirmationWindow(string title, string message, string confirmLabel, string declineLabel)
    {
        Title = title;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        MinWidth = 420;
        MaxWidth = 560;

        // S100/T48: la ventana y los botones no dependen del tema global de Wpf.Ui; con el tema oscuro los
        // botones heredaban texto/fondo claros y quedaban invisibles sobre este fondo blanco.
        Background = Brushes.White;
        Foreground = Brushes.Black;

        // S92: el modal nunca puede ser más alto que el área de trabajo; si el mensaje no cabe, se desplaza
        // dentro del ScrollViewer y los botones de confirmar/negar quedan siempre visibles abajo.
        double workAreaHeight = SystemParameters.WorkArea.Height;
        double available = workAreaHeight > 0 ? workAreaHeight * 0.85 : DialogMaxHeight;
        MaxHeight = Math.Max(220, Math.Min(DialogMaxHeight, available));
        double messageMaxHeight = Math.Max(80, MaxHeight - ActionsAndChromeHeight);

        Content = BuildContent(message, confirmLabel, declineLabel, messageMaxHeight);
    }

    private static UIElement BuildContent(
        string message,
        string confirmLabel,
        string declineLabel,
        double messageMaxHeight)
    {
        Grid layout = new() { Margin = new Thickness(24) };
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        ScrollViewer scroll = new()
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = messageMaxHeight,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 500,
                FontSize = 13,
                Foreground = Brushes.Black,
            },
        };

        layout.Children.Add(scroll);

        StackPanel actions = new()
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0),
        };

        actions.Children.Add(CreateButton(declineLabel, confirms: false));
        actions.Children.Add(CreateButton(confirmLabel, confirms: true));

        Grid.SetRow(actions, 1);
        layout.Children.Add(actions);

        return layout;
    }

    private static Button CreateButton(string label, bool confirms)
    {
        Button button = new()
        {
            Style = null,
            Content = label,
            MinWidth = 130,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(8, 0, 0, 0),
            Background = confirms
                ? new SolidColorBrush(Color.FromRgb(0x1F, 0x4E, 0x79))
                : new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xE8)),
            Foreground = confirms ? Brushes.White : Brushes.Black,
            BorderBrush = confirms
                ? new SolidColorBrush(Color.FromRgb(0x17, 0x3B, 0x5C))
                : new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)),
            BorderThickness = new Thickness(1),
            FontWeight = confirms ? FontWeights.SemiBold : FontWeights.Normal,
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
