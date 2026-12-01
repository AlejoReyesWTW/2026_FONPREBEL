using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.Views;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// A100: la cabecera de cada tarjeta obligatoria para el funcionamiento mínimo arranca con un asterisco rojo.
/// La expectativa no sale de una lista escrita a mano: sale de la misma declaración que usa la compuerta que
/// decide si se puede iniciar —<see cref="ValidatedFieldViewModel.IsRequirementActive"/>—, así que si la
/// compuerta empieza a exigir otra tarjeta, la prueba la sigue sin tocarla.
/// </summary>
public sealed class SettingsMandatoryCardAsteriskTests
{
    /// <summary>A100: rojo de la marca, el mismo de los campos obligatorios de la pantalla.</summary>
    private static readonly Color MandatoryMarkColor = Color.FromRgb(0xC4, 0x2B, 0x1C);

    [Fact]
    public async Task Only_the_cards_the_gate_requires_carry_the_asterisk()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        string[] expected = RequiredCardTitles(context);

        Assert.Equal(expected, MarkedCardTitles(context));
        Assert.Contains(context.Settings.Fill.Title, expected);
        Assert.DoesNotContain(context.Settings.Output.Title, expected);
    }

    /// <summary>
    /// §2.9.2 r7 y A100 r7: encender el proxy vuelve obligatorio su texto, así que la compuerta pasa a exigirlo
    /// y la tarjeta que lo muestra —«Correo» (S37)— recibe el asterisco sin que nadie lo haya escrito aparte.
    /// </summary>
    [Fact]
    public async Task Turning_on_the_proxy_adds_its_card_because_the_gate_starts_requiring_that_text()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        context.Settings.Proxy.IsProxyEnabled = true;

        string[] expected = RequiredCardTitles(context);

        Assert.Contains(context.Settings.Email.Title, expected);
        Assert.Contains(context.Settings.Fill.Title, expected);
        Assert.Equal(expected, MarkedCardTitles(context));
    }

    [Fact]
    public async Task The_asterisk_is_the_red_of_the_mandatory_fields()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        Color[] colours = AsteriskColours(context);

        Assert.NotEmpty(colours);
        Assert.All(colours, colour => Assert.Equal(MandatoryMarkColor, colour));
    }

    /// <summary>
    /// Las tarjetas que la compuerta exige, derivadas de la declaración que la compuerta lee: un campo con
    /// <see cref="ValidatedFieldViewModel.IsRequirementActive"/> verdadero hace obligatoria la tarjeta que lo
    /// muestra.
    /// </summary>
    private static string[] RequiredCardTitles(ConfigurationTestContext context) =>
        context.Settings.AllFields
            .Where(field => field.IsRequirementActive)
            .Select(field => CardShowing(context, field))
            .Distinct()
            .Select(card => card.Title)
            .ToArray();

    /// <summary>La tarjeta que muestra el campo. S37: los campos del proxy se muestran dentro de «Correo».</summary>
    private static SettingsSectionViewModel CardShowing(
        ConfigurationTestContext context,
        ValidatedFieldViewModel field)
    {
        SettingsSectionViewModel owner = context.Settings.Sections.Single(section => section.Fields.Contains(field));

        SettingsSectionViewModel? card = context.Settings.Cards
            .FirstOrDefault(candidate => ReferenceEquals(candidate, owner));

        if (card is not null)
        {
            return card;
        }

        Assert.Equal(context.Settings.Proxy, owner);

        return context.Settings.Email;
    }

    /// <summary>Los asteriscos visibles en la cabecera de cada tarjeta, con el color ya resuelto.</summary>
    private static Color[] AsteriskColours(ConfigurationTestContext context)
    {
        Color[] colours = [];

        RunOnUiThread(() =>
        {
            SettingsView view = CreateView(context);

            colours = FindVisualChildren<TextBlock>(view)
                .Where(label => label.Text == "*" && label.Visibility == Visibility.Visible)
                .Select(asterisk => asterisk.Foreground is SolidColorBrush brush ? brush.Color : default)
                .ToArray();
        });

        return colours;
    }

    private static string[] MarkedCardTitles(ConfigurationTestContext context)
    {
        string[] titles = [];

        RunOnUiThread(() =>
        {
            SettingsView view = CreateView(context);

            titles = FindVisualChildren<TextBlock>(view)
                .Where(label => label.Text == "*" && label.Visibility == Visibility.Visible)
                .Select(asterisk => FindVisualChildren<TextBlock>(CardOf(asterisk))
                    .First(label => label.DataContext is SettingsSectionViewModel))
                .Select(title => title.Text)
                .ToArray();
        });

        return titles;
    }

    /// <summary>La tarjeta que contiene la marca, sin depender de su posición.</summary>
    private static DependencyObject CardOf(DependencyObject child)
    {
        DependencyObject? current = child;

        while (current is not null && current is not Wpf.Ui.Controls.Card)
        {
            current = VisualTreeHelper.GetParent(current);
        }

        Assert.NotNull(current);

        return current!;
    }

    private static SettingsView CreateView(ConfigurationTestContext context)
    {
        SettingsView view = new() { DataContext = context.Settings, Width = 1180, Height = 760 };
        view.Measure(new Size(1180, 760));
        view.Arrange(new Rect(0, 0, 1180, 760));
        view.UpdateLayout();

        return view;
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is T match)
            {
                yield return match;
            }

            foreach (T descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }

    /// <summary>Ejecuta el cuerpo en un hilo STA, como hace WPF al mostrar la sección.</summary>
    private static void RunOnUiThread(Action body)
    {
        Exception? failure = null;

        Thread thread = new(() =>
        {
            try
            {
                body();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "El hilo de interfaz no terminó a tiempo.");

        if (failure is not null)
        {
            throw failure;
        }
    }
}
