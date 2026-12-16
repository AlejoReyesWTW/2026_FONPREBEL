using System.Windows;
using System.Windows.Controls;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.Views;
using FonPrebel.Tests.Configuration;
using FonPrebel.Tests.Presentation;

namespace FonPrebel.Tests.Views;

/// <summary>
/// §2.9.3 (spec 0.33, S72): la tarjeta «Correo y credenciales» muestra la contraseña guardada en un campo
/// enmascarado con su botón de ojo, ofrece el botón Eliminar correo y la leyenda de «sin correo», y ya no
/// muestra servidor, puerto, seguridad, remitente ni tiempo de espera.
/// </summary>
public sealed class EmailCardViewTests
{
    [Fact]
    public async Task The_password_is_shown_in_a_masked_box_with_the_eye_button()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        Assert.True(await context.Settings.SaveAsync());
        await context.Settings.LoadAsync();

        PasswordBoxState? state = ReadPasswordBox(context);

        Assert.NotNull(state);
        Assert.True(state!.RevealButtonEnabled, "el campo de contraseña tiene botón de ojo (§2.9.3 r1).");
        Assert.Equal("contrasena-de-prueba", state.Password);
        Assert.True(state.IsReadOnly, "sin el lápiz el campo no acepta escritura (§2.9.2 r14).");
    }

    [Fact]
    public async Task Pressing_the_pencil_lets_the_masked_box_write_the_password_into_the_screen()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.Settings.Email.IsExpanded = true;
        context.Settings.Email.Password.BeginEditCommand.Execute(null);

        StaTest.Run(() =>
        {
            SettingsView view = CreateView(context);
            Wpf.Ui.Controls.PasswordBox box = VisualTreeSearch.Find<Wpf.Ui.Controls.PasswordBox>(view).Single();

            Assert.False(box.IsReadOnly, "el lápiz habilita el campo (§2.9.2 r14).");

            // El control está enmascarado: lo que se escribe en él llega al campo de la pantalla.
            box.Password = "contrasena-de-prueba";

            return box.Password;
        });

        Assert.Equal("contrasena-de-prueba", context.Settings.Email.Password.Value);
    }

    [Fact]
    public async Task The_delete_button_is_offered_with_the_legend()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        (DeleteButtonState? delete, LegendState? legend) = ReadDeleteAndLegend(context);

        Assert.NotNull(delete);
        Assert.Equal("Eliminar correo", delete!.Content);
        Assert.True(delete.HasCommand);

        Assert.NotNull(legend);
        Assert.Equal("Para enviar correos, debe configurar un correo", legend!.Text);
        Assert.Equal(EmailSettingsViewModel.MissingEmailLegend, legend.Text);
        Assert.Equal(Visibility.Visible, legend.Visibility);
    }

    [Fact]
    public async Task The_legend_is_hidden_once_there_is_an_active_email()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.FillValidValues();
        Assert.True(await context.Settings.SaveAsync());
        await context.Settings.LoadAsync();

        (_, LegendState? legend) = ReadDeleteAndLegend(context);

        Assert.NotNull(legend);
        Assert.NotEqual(Visibility.Visible, legend!.Visibility);
    }

    [Fact]
    public async Task The_card_no_longer_shows_server_port_security_or_sender()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        string[] texts = ReadTexts(context);

        Assert.DoesNotContain(texts, text => text.Contains("Servidor", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(texts, text => text.Contains("Puerto", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(texts, text => text.Contains("Seguridad de la conexión", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(texts, text => text.Contains("Remitente", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_card_shows_its_new_title()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        Assert.Contains("Correo y credenciales", ReadTexts(context));
    }

    /// <summary>§2.9.3 r7: la tarjeta tiene el campo Copia (CC) visible.</summary>
    [Fact]
    public async Task The_card_shows_the_copy_field()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();

        Assert.Contains("Copia (CC)", ReadTexts(context));
    }

    /// <summary>§2.9.3 r7: el campo Copia (CC) es un cuadro de texto enlazado al campo de la tarjeta.</summary>
    [Fact]
    public async Task The_copy_field_is_bound_to_a_text_box()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        context.Settings.Email.IsExpanded = true;

        bool found = StaTest.Run(() =>
        {
            SettingsView view = CreateView(context);

            return VisualTreeSearch.Find<Wpf.Ui.Controls.TextBox>(view)
                .Any(box => ReferenceEquals(box.DataContext, context.Settings.Email.Cc));
        });

        Assert.True(found, "el campo Copia (CC) se muestra con el mismo control de texto de la tarjeta.");
    }

    private static PasswordBoxState? ReadPasswordBox(ConfigurationTestContext context)
    {
        context.Settings.Email.IsExpanded = true;

        PasswordBoxState[] found = StaTest.Run(() =>
        {
            SettingsView view = CreateView(context);

            return VisualTreeSearch.Find<Wpf.Ui.Controls.PasswordBox>(view)
                .Select(box => new PasswordBoxState(box.RevealButtonEnabled, box.Password, box.IsReadOnly, box.IsEnabled))
                .ToArray();
        });

        return found.SingleOrDefault();
    }

    private static (DeleteButtonState? Delete, LegendState? Legend) ReadDeleteAndLegend(
        ConfigurationTestContext context)
    {
        context.Settings.Email.IsExpanded = true;

        return StaTest.Run(() =>
        {
            SettingsView view = CreateView(context);

            Button? button = VisualTreeSearch.Find<Button>(view)
                .FirstOrDefault(candidate => candidate.Content as string == "Eliminar correo");

            TextBlock? legend = VisualTreeSearch.Find<TextBlock>(view)
                .FirstOrDefault(text => text.Text == EmailSettingsViewModel.MissingEmailLegend);

            DeleteButtonState? delete = button is null
                ? null
                : new DeleteButtonState(button.Content as string, button.Command is not null);

            LegendState? legendState = legend is null
                ? null
                : new LegendState(legend.Text, legend.Visibility);

            return (delete, legendState);
        });
    }

    private static string[] ReadTexts(ConfigurationTestContext context)
    {
        context.Settings.Email.IsExpanded = true;

        return StaTest.Run(() =>
        {
            SettingsView view = CreateView(context);

            return VisualTreeSearch.Find<TextBlock>(view)
                .Select(text => text.Text)
                .Where(text => !string.IsNullOrEmpty(text))
                .ToArray();
        });
    }

    private static SettingsView CreateView(ConfigurationTestContext context)
    {
        SettingsView view = new() { DataContext = context.Settings };

        VisualTreeSearch.Realize(view);

        return view;
    }

    /// <summary>Lo que la prueba lee del control antes de salir del hilo de interfaz.</summary>
    private sealed record PasswordBoxState(bool RevealButtonEnabled, string Password, bool IsReadOnly, bool IsEnabled);

    private sealed record DeleteButtonState(string? Content, bool HasCommand);

    private sealed record LegendState(string Text, Visibility Visibility);
}
