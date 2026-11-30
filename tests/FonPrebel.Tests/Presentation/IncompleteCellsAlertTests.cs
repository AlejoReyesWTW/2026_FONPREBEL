using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels;
using FonPrebel.Presentation.ViewModels.Execution;
using FonPrebel.Presentation.Views;
using WpfApplication = System.Windows.Application;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// S59 (A68): después de una corrida que dejó grupos sin completar, la pantalla Ejecución muestra una alerta
/// amarilla con el texto acordado y, debajo, cuántos grupos quedaron sin completar de cuántos. La alerta no
/// aparece antes de ninguna corrida, se va cuando una corrida deja todo completo y se va también cuando
/// empieza otra corrida.
/// </summary>
/// <remarks>
/// No es la alerta de configuración mínima (S48): esa es independiente y no se toca. Las pruebas usan dobles,
/// así que ningún libro real se abre ni se escribe.
/// </remarks>
public sealed class IncompleteCellsAlertTests
{
    private const string StylesUri = "/Fonprebel;component/Presentation/Resources/ExecutionStyles.xaml";

    /// <summary>S59: el texto acordado, con sus dos párrafos y sin cambiarle una letra.</summary>
    private const string AgreedText =
        "Una o varias celdas no se pudieron completar ni calcular porque hay incongruencias entre la BASE y la " +
        "PLANILLA. El resto del archivo se completó correctamente." +
        "\n\n" +
        "Revise el apartado de Logs: allí encontrará el detalle de cuáles filas no se pudieron llenar, para " +
        "tomar acción.";

    private static readonly Color AlertBackground = Color.FromRgb(0xFF, 0xF3, 0xCD);
    private static readonly Color AlertBorder = Color.FromRgb(0x9D, 0x5D, 0x00);
    private static readonly Color AlertText = Color.FromRgb(0x6B, 0x3F, 0x00);

    [Fact]
    public void The_alert_never_appears_before_any_run()
    {
        using RunFixture fixture = new();

        fixture.Gate.Report(true);

        Assert.False(fixture.Execution.HasIncompleteCellsAlert);
        Assert.Equal(string.Empty, fixture.Execution.IncompleteCellsCountText);
    }

    /// <summary>
    /// S59: la corrida que dejó grupos sin completar y escribió el resto deja la alerta con el texto acordado y
    /// el conteo de grupos sin completar sobre el total de grupos de la PLANILLA.
    /// </summary>
    [Fact]
    public async Task A_run_that_leaves_groups_untouched_shows_the_alert_with_the_agreed_text()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWith(untouched: 2, groups: 5);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.HasIncompleteCellsAlert);
        Assert.Equal(AgreedText, fixture.Execution.IncompleteCellsAlertText);

        // El conteo va en español neutro y con la palabra en singular o plural según corresponda.
        Assert.Equal("2 grupos sin completar de 5.", fixture.Execution.IncompleteCellsCountText);
    }

    [Fact]
    public async Task The_count_speaks_in_singular_when_only_one_group_is_left()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWith(untouched: 1, groups: 3);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.HasIncompleteCellsAlert);
        Assert.Equal("1 grupo sin completar de 3.", fixture.Execution.IncompleteCellsCountText);
    }

    /// <summary>S59: cuando la corrida deja todo completo, la pantalla no advierte nada.</summary>
    [Fact]
    public async Task A_run_that_completes_every_group_leaves_no_alert()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWith(untouched: 2, groups: 5);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.HasIncompleteCellsAlert);

        fixture.Calculator.Plan = PlanWith(untouched: 0, groups: 5);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.HasIncompleteCellsAlert);
        Assert.Equal(string.Empty, fixture.Execution.IncompleteCellsCountText);
        Assert.Equal(ExecutionNotices.RunCompletedOutcome, fixture.Execution.RunResultText);
    }

    /// <summary>S59 y A68: la alerta de la corrida anterior no sobrevive al inicio de una corrida nueva.</summary>
    [Fact]
    public async Task A_new_run_hides_the_alert_of_the_previous_one()
    {
        using RunFixture fixture = new();
        fixture.Gate.Report(true);
        fixture.Calculator.Plan = PlanWith(untouched: 2, groups: 5);

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.True(fixture.Execution.HasIncompleteCellsAlert);

        // La corrida nueva no llega a calcular: se detiene en la lectura y no deja nada que advertir.
        fixture.Reader.Failure = new WorkbookReadException("La hoja «AGOSTO» no existe en el libro indicado.");

        await fixture.Execution.StartCommand.ExecuteAsync(null);

        Assert.False(fixture.Execution.HasIncompleteCellsAlert);
        Assert.Equal(string.Empty, fixture.Execution.IncompleteCellsCountText);
    }

    /// <summary>
    /// A68: la alerta usa la paleta ámbar que ya tiene la pantalla, se apila en un Grid —no en un StackPanel
    /// horizontal, que no deja envolver el texto—, envuelve sus dos párrafos y tiene nombre accesible.
    /// </summary>
    [Fact]
    public void The_alert_reuses_the_amber_palette_in_a_grid_that_wraps_and_is_accessible()
    {
        StaTest.Run(() =>
        {
            Style style = Assert.IsType<Style>(LoadStyles()["IncompleteCellsAlert"]);

            Assert.Equal(AlertBackground, ColorOf(Setter(style, Control.BackgroundProperty)));
            Assert.Equal(AlertBorder, ColorOf(Setter(style, Border.BorderBrushProperty)));
            Assert.Equal(AlertText, ColorOf(Setter(style, TextElement.ForegroundProperty)));
            Assert.Equal(Visibility.Collapsed, Assert.IsType<Visibility>(Setter(style, UIElement.VisibilityProperty)));

            DataTrigger shown = Assert.Single(style.Triggers.OfType<DataTrigger>());

            Assert.Equal(
                nameof(ExecutionViewModel.HasIncompleteCellsAlert),
                Assert.IsType<Binding>(shown.Binding).Path?.Path);
            Assert.Equal("True", shown.Value?.ToString());
            Assert.Equal(Visibility.Visible, Assert.IsType<Visibility>(Assert.Single(shown.Setters.OfType<Setter>()).Value));

            ExecutionView view = new();
            Border bar = Assert.IsType<Border>(view.FindName("IncompleteCellsAlertBar"));

            // Cerrada mientras no haya corrida: el ViewModel no la enciende solo.
            Assert.Equal(Visibility.Collapsed, bar.Visibility);
            Assert.Equal("Alerta de celdas sin completar", AutomationProperties.GetName(bar));

            // Grid con columna de ícono y columna de texto: un StackPanel horizontal daría ancho infinito y el
            // texto no envolvería.
            Grid layout = Assert.IsType<Grid>(bar.Child);
            Assert.Equal(2, layout.ColumnDefinitions.Count);

            TextBlock[] texts = Children<TextBlock>(layout).ToArray();

            Assert.NotEmpty(texts);
            Assert.All(texts, text => Assert.Equal(TextWrapping.Wrap, text.TextWrapping));
            Assert.Contains(texts, text => BoundPath(text) == nameof(ExecutionViewModel.IncompleteCellsAlertText));
            Assert.Contains(texts, text => BoundPath(text) == nameof(ExecutionViewModel.IncompleteCellsCountText));
        });
    }

    /// <summary>Plan con trabajo para escribir y la cantidad de grupos sin tocar que pide la prueba.</summary>
    private static PlanillaFillPlan PlanWith(int untouched, int groups) =>
        new([new PlanillaFillValue(3, "CUOTA MENSUAL", "10")], [], [], [], [], [])
        {
            Groups = groups,
            UntouchedGroups =
            [
                .. Enumerable
                    .Range(0, untouched)
                    .Select(index => new PlanillaFillUntouchedGroup(
                        8 + (index * 4),
                        "15376" + index,
                        "2314" + index,
                        2,
                        "La PLANILLA ya trae escrito otro valor en este grupo")),
            ],
        };

    private static ResourceDictionary LoadStyles() =>
        Assert.IsType<ResourceDictionary>(
            WpfApplication.LoadComponent(new Uri(StylesUri, UriKind.Relative)));

    private static object? Setter(Style style, DependencyProperty property) =>
        Assert.Single(style.Setters.OfType<Setter>(), setter => setter.Property == property).Value;

    private static Color ColorOf(object? value) => Assert.IsType<SolidColorBrush>(value).Color;

    private static string? BoundPath(DependencyObject element) =>
        BindingOperations.GetBinding(element, TextBlock.TextProperty)?.Path.Path;

    private static IEnumerable<T> Children<T>(DependencyObject parent)
        where T : DependencyObject
    {
        foreach (object? child in LogicalTreeHelper.GetChildren(parent))
        {
            if (child is not DependencyObject node)
            {
                continue;
            }

            if (node is T match)
            {
                yield return match;
            }

            foreach (T nested in Children<T>(node))
            {
                yield return nested;
            }
        }
    }
}
