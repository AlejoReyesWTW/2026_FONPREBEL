using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using FonPrebel.Application.Services;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.Views;
using WpfApplication = System.Windows.Application;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S48 y S49: la barra amarilla permanente de la pantalla Ejecución y el color del botón INICIAR.
/// </summary>
/// <remarks>
/// El color del botón es una decisión visual, así que acá no se mide un píxel: se comprueba la estructura
/// que la sostiene —que el estilo declare los dos estados sobre el mismo estado de habilitación que usa el
/// comando— y que la vista use ese estilo y enlace la habilitación al estado de la acción principal. La barra
/// amarilla se verifica igual: su visibilidad cuelga del estado de configuración mínima del ViewModel.
/// </remarks>
public sealed class ExecutionAlertAndStartButtonTests
{
    private const string StylesUri = "/FonPrebel;component/Presentation/Resources/ExecutionStyles.xaml";

    private static readonly Color AlertBackground = Color.FromRgb(0xFF, 0xF3, 0xCD);
    private static readonly Color AlertBorder = Color.FromRgb(0x9D, 0x5D, 0x00);
    private static readonly Color AlertText = Color.FromRgb(0x6B, 0x3F, 0x00);
    private static readonly Color StartEnabled = Color.FromRgb(0x10, 0x7C, 0x10);
    private static readonly Color StartDisabled = Color.FromRgb(0xA9, 0xC3, 0xA9);

    [Fact]
    public void The_alert_bar_is_a_yellow_bar_bound_to_the_missing_configuration_state()
    {
        StaTest.Run(() =>
        {
            Style style = Assert.IsType<Style>(LoadStyles()["MinimumConfigurationAlert"]);

            Assert.Equal(AlertBackground, ColorOf(Setter(style, Control.BackgroundProperty)));
            Assert.Equal(AlertBorder, ColorOf(Setter(style, Border.BorderBrushProperty)));
            Assert.Equal(new Thickness(4, 0, 0, 0), Assert.IsType<Thickness>(Setter(style, Border.BorderThicknessProperty)));
            Assert.Equal(AlertText, ColorOf(Setter(style, TextElement.ForegroundProperty)));

            DataTrigger shown = Assert.Single(style.Triggers.OfType<DataTrigger>());

            Assert.Equal(nameof(ExecutionViewModel.IsMinimumConfigurationMissing), Assert.IsType<System.Windows.Data.Binding>(shown.Binding).Path?.Path);
            Assert.Equal("True", shown.Value?.ToString());

            Setter visibility = Assert.Single(shown.Setters.OfType<Setter>());
            Assert.Equal(Visibility.Visible, Assert.IsType<Visibility>(visibility.Value));
        });
    }

    [Fact]
    public void The_start_button_style_has_a_vivid_enabled_green_and_a_muted_disabled_green()
    {
        StaTest.Run(() =>
        {
            Style style = Assert.IsType<Style>(LoadStyles()["StartActionButton"]);
            ControlTemplate template = Assert.IsType<ControlTemplate>(Setter(style, Control.TemplateProperty));

            // El estado habilitado es el verde vivo de la superficie de la plantilla.
            Border surface = Assert.IsType<Border>(template.LoadContent());
            Assert.Equal(StartEnabled, ColorOf(surface.Background));

            // El estado deshabilitado cuelga del mismo IsEnabled que enlaza la vista con el estado de la acción.
            Trigger disabled = Assert.Single(
                template.Triggers.OfType<Trigger>(),
                trigger => trigger.Property == UIElement.IsEnabledProperty && Equals(trigger.Value, false));

            Setter muted = Assert.Single(
                disabled.Setters.OfType<Setter>(),
                setter => setter.TargetName == "Surface" && setter.Property == Border.BackgroundProperty);

            Assert.Equal(StartDisabled, ColorOf(muted.Value));
            Assert.NotEqual(StartEnabled, ColorOf(muted.Value));
        });
    }

    [Fact]
    public void The_start_button_in_the_screen_uses_the_style_and_the_same_gate_as_its_command()
    {
        StaTest.Run(() =>
        {
            ExecutionView view = new();

            Border alert = Assert.IsType<Border>(view.FindName("MinimumConfigurationAlertBar"));
            Button start = Assert.IsAssignableFrom<Button>(view.FindName("StartButton"));

            Assert.Equal(Visibility.Collapsed, alert.Visibility);

            // El botón trae el estilo de la barra de acciones: la misma superficie verde viva del estilo.
            ControlTemplate template = Assert.IsType<ControlTemplate>(Setter(Assert.IsType<Style>(start.Style), Control.TemplateProperty));
            Border surface = Assert.IsType<Border>(template.LoadContent());

            Assert.Equal(StartEnabled, ColorOf(surface.Background));
            Assert.Equal(
                nameof(ExecutionViewModel.PrimaryActionIsEnabled),
                System.Windows.Data.BindingOperations.GetBinding(start, UIElement.IsEnabledProperty)?.Path.Path);

            // A95: el gate cambió de nombre porque ahora responde «¿puedo actuar?» y no sólo «¿puedo iniciar?».
            // La protección es la misma, así que se mide sobre el estado y no sobre el nombre del enlace.
            ConfigurationReadinessGate gate = new();
            using ExecutionViewModel execution = new(gate);
            ExecutionView bound = new() { DataContext = execution };
            VisualTreeSearch.Realize(bound);

            Button boundStart = Assert.IsAssignableFrom<Button>(bound.FindName("StartButton"));

            // Sin la configuración mínima el botón está deshabilitado y la acción que dispara tampoco se puede
            // ejecutar: el botón y su comando son la misma acción y comparten el mismo gate.
            Assert.Same(execution.PrimaryActionCommand, boundStart.Command);
            Assert.False(execution.PrimaryActionCommand.CanExecute(null));
            Assert.False(boundStart.IsEnabled);

            gate.Report(true);

            // Con la configuración mínima completa se habilitan juntos, sin que el botón abra nada por su cuenta.
            Assert.True(execution.PrimaryActionCommand.CanExecute(null));
            Assert.True(boundStart.IsEnabled);
        });
    }

    [Fact]
    public void The_alert_is_shown_while_the_minimum_configuration_is_missing_and_hidden_when_it_is_complete()
    {
        ConfigurationReadinessGate gate = new();
        using ExecutionViewModel execution = new(gate);

        // Sin base de por medio: el gate es lo único que decide, como en la pantalla real.
        Assert.True(execution.IsMinimumConfigurationMissing);
        Assert.Equal(
            "Falta configurar lo mínimo para empezar. Ve a Configuración → «Lectura de la BASE y completado de la PLANILLA DE COBROS» y carga la ruta de la BASE y la de la PLANILLA.",
            execution.MinimumConfigurationAlertText);

        gate.Report(true);

        Assert.False(execution.IsMinimumConfigurationMissing);

        // S48: no se cierra con un clic; vuelve sola si la configuración mínima se invalida otra vez.
        gate.Report(false);

        Assert.True(execution.IsMinimumConfigurationMissing);
    }

    [Fact]
    public void The_alert_state_notifies_the_screen_when_the_gate_changes()
    {
        ConfigurationReadinessGate gate = new();
        using ExecutionViewModel execution = new(gate);
        List<string> changed = new();

        execution.PropertyChanged += (_, args) => changed.Add(args.PropertyName ?? string.Empty);

        gate.Report(true);

        Assert.Contains(nameof(ExecutionViewModel.IsMinimumConfigurationMissing), changed);
        Assert.Contains(nameof(ExecutionViewModel.CanStart), changed);
    }

    [Fact]
    public void The_alert_text_says_what_is_missing_and_where_to_configure_it_without_naming_optionals()
    {
        string text = ExecutionViewModel.MinimumConfigurationAlert;

        Assert.Contains("Configuración", text, StringComparison.Ordinal);
        Assert.Contains("Lectura de la BASE y completado de la PLANILLA DE COBROS", text, StringComparison.Ordinal);
        Assert.Contains("BASE", text, StringComparison.Ordinal);
        Assert.Contains("PLANILLA", text, StringComparison.Ordinal);

        // S48: la barra habla sólo del mínimo; el correo, los PDF y SharePoint son datos opcionales.
        Assert.DoesNotContain("correo", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PDF", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SharePoint", text, StringComparison.OrdinalIgnoreCase);
    }

    private static ResourceDictionary LoadStyles() =>
        Assert.IsType<ResourceDictionary>(
            WpfApplication.LoadComponent(new Uri(StylesUri, UriKind.Relative)));

    private static object? Setter(Style style, DependencyProperty property) =>
        Assert.Single(style.Setters.OfType<Setter>(), setter => setter.Property == property).Value;

    private static Color ColorOf(object? value) => Assert.IsType<SolidColorBrush>(value).Color;
}
