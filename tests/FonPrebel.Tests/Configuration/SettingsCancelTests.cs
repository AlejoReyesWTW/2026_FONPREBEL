using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Presentation.ViewModels.Config;
using FonPrebel.Presentation.Views;

namespace FonPrebel.Tests.Configuration;

/// <summary>
/// A99: con algo editado y Guardar habilitado aparece Cancelar al lado, y al pulsarlo se descarta <em>todo</em>
/// lo editado en todas las tarjetas y la pantalla vuelve a los valores guardados. Descartar no pide
/// confirmación porque no destruye nada guardado, y sin nada pendiente el botón no está.
/// </summary>
public sealed class SettingsCancelTests
{
    /// <summary>Texto del botón que descarta la edición de toda la pantalla.</summary>
    private const string CancelLabel = "Cancelar";

    [Fact]
    public async Task The_cancel_button_is_not_shown_while_there_is_nothing_to_discard()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        await context.FillAndSaveAsync();

        CancelButton? cancel = CancelButtonOf(context);

        Assert.True(
            cancel is null || cancel.Value.Visibility != Visibility.Visible,
            "sin nada pendiente la pantalla no ofrece descartar.");
    }

    [Fact]
    public async Task The_cancel_button_appears_as_soon_as_save_is_enabled()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        await context.FillAndSaveAsync();

        context.Settings.Email.Account.Value = "otro.correo@ejemplo.test";
        await context.Settings.Email.Account.PendingValidation;

        Assert.True(context.Settings.CanSave);

        CancelButton? cancel = CancelButtonOf(context);

        Assert.NotNull(cancel);
        Assert.Equal(Visibility.Visible, cancel!.Value.Visibility);
        Assert.True(cancel.Value.IsEnabled, "el botón de descartar acompaña a Guardar cuando hay algo que descartar.");
    }

    /// <summary>
    /// A99 r1-r4: dos tarjetas editadas y un solo Cancelar. Vuelven las dos a lo guardado, Guardar se apaga y
    /// las marcas de validación quedan limpias; el almacén no recibe ninguna escritura.
    /// </summary>
    [Fact]
    public async Task One_cancel_discards_the_edits_of_every_card_and_returns_to_the_saved_values()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        await context.FillAndSaveAsync();

        context.Settings.Email.Account.Value = "otro.correo@ejemplo.test";
        context.Settings.Output.Folder.Value = context.Database.Paths.Root;

        await context.Settings.Email.Account.PendingValidation;
        await context.Settings.Output.Folder.PendingValidation;

        Assert.True(context.Settings.CanSave);
        Assert.True(context.Settings.Email.Account.HasValueChanged);
        Assert.True(context.Settings.Output.Folder.HasValueChanged);

        int writes = context.WriteCount;

        await RunOnUiThreadAsync(async () =>
        {
            IAsyncRelayCommand cancel = CancelCommandOf(CreateView(context), context);

            await cancel.ExecuteAsync(null);

            Assert.Equal("seguros.fonprebel@ejemplo.test", context.Settings.Email.Account.Value);
            Assert.Equal(context.OutputFolder, context.Settings.Output.Folder.Value);
            Assert.False(context.Settings.Email.Account.HasValueChanged);
            Assert.False(context.Settings.Output.Folder.HasValueChanged);

            Assert.False(context.Settings.CanSave);
            Assert.False(context.Settings.SaveCommand.CanExecute(null));

            Assert.All(
                context.Settings.AllFields,
                field => Assert.False(
                    field.ShowsError || field.ShowsWarning || field.ShowsSuccess || field.ShowsPending,
                    $"el campo «{field.Label}» conserva una marca de validación después de descartar."));

            Assert.Equal(writes, context.WriteCount);
        });
    }

    /// <summary>
    /// S149 (T96): al descartar, las comprobaciones que la propia recarga puso en marcha pueden terminar
    /// después de que Cancelar ya volvió. La promesa de A99 r4 —después de descartar no queda ninguna marca de
    /// validación— tiene que cumplirse también cuando la comprobación llega tarde, no sólo cuando el
    /// temporizador de la prueba alcanzó a correr antes. El indicador de esta prueba dura 200 ms, como el de
    /// la pantalla real (800 ms): el tiempo que tarda la comprobación es el de la aplicación, no el del reloj
    /// de la prueba.
    /// </summary>
    [Fact]
    public async Task S149_cancelling_leaves_no_validation_mark_when_the_reload_validations_finish_later()
    {
        using ConfigurationTestContext context = new(TimeSpan.FromMilliseconds(200));
        await context.LoadAsync();
        await context.FillAndSaveAsync();

        context.Settings.Email.Account.Value = "otro.correo@ejemplo.test";
        context.Settings.Output.Folder.Value = context.Database.Paths.Root;
        await context.Settings.Email.Account.PendingValidation;
        await context.Settings.Output.Folder.PendingValidation;

        Assert.True(context.Settings.CanSave);

        await context.Settings.CancelAsync();

        // Las comprobaciones que la recarga disparó terminan acá, cuando Cancelar ya había vuelto.
        await Task.WhenAll(context.Settings.AllFields.Select(field => field.PendingValidation));

        Assert.Equal("seguros.fonprebel@ejemplo.test", context.Settings.Email.Account.Value);
        Assert.Equal(context.OutputFolder, context.Settings.Output.Folder.Value);
        Assert.False(context.Settings.CanSave);
        Assert.All(
            context.Settings.AllFields,
            field => Assert.False(
                field.ShowsError || field.ShowsWarning || field.ShowsSuccess || field.ShowsPending,
                $"el campo «{field.Label}» vuelve a mostrar una marca de validación después de descartar."));
    }

    /// <summary>
    /// S149 (T96): la promesa de A99 r4 —después de descartar no queda ninguna marca de validación— también
    /// vale cuando la comprobación termina de después de la limpieza. El orden no depende del reloj: la
    /// comprobación se retiene a voluntad de la prueba, se limpian las marcas —lo que hacen Cancelar y
    /// Guardar— y recién entonces la comprobación termina. El campo no vuelve a pintarse, pero sí queda con su
    /// estado semántico al día.
    /// </summary>
    [Fact]
    public async Task S149_a_validation_that_finishes_after_the_marks_were_cleared_does_not_paint_them_again()
    {
        using ManualResetEventSlim release = new(false);
        ValidatedFieldViewModel field = new(
            "Correo",
            _ =>
            {
                release.Wait(TimeSpan.FromSeconds(10));
                return FonPrebel.Application.Validation.ValidationResult.Valid;
            },
            minimumIndicatorDuration: TimeSpan.Zero);

        field.Value = "seguros.fonprebel@ejemplo.test";
        Task validation = field.PendingValidation;

        Assert.True(field.IsValidating, "La comprobación tiene que estar en vuelo.");

        field.ClearIndicator();

        release.Set();
        await validation;

        Assert.False(field.HasIndicator);
        Assert.False(field.ShowsSuccess);
        Assert.False(field.ShowsError);
        Assert.False(field.ShowsWarning);
        Assert.False(field.ShowsPending);
        Assert.True(field.IsValid, "La comprobación ocurrió y el campo quedó válido.");
    }

    /// <summary>Un segundo Cancelar con todo descartado no vuelve a escribir ni habilita Guardar.</summary>
    [Fact]
    public async Task Cancelling_twice_keeps_the_saved_values_and_enables_nothing()
    {
        using ConfigurationTestContext context = new();
        await context.LoadAsync();
        await context.FillAndSaveAsync();

        context.Settings.Email.Account.Value = "otro.correo@ejemplo.test";
        await context.Settings.Email.Account.PendingValidation;

        await RunOnUiThreadAsync(async () =>
        {
            IAsyncRelayCommand cancel = CancelCommandOf(CreateView(context), context);

            await cancel.ExecuteAsync(null);

            Assert.Equal("seguros.fonprebel@ejemplo.test", context.Settings.Email.Account.Value);
            Assert.False(context.Settings.CanSave);

            context.Settings.Email.Account.Value = "otro.correo@ejemplo.test";
            await context.Settings.Email.Account.PendingValidation;

            await cancel.ExecuteAsync(null);

            Assert.Equal("seguros.fonprebel@ejemplo.test", context.Settings.Email.Account.Value);
            Assert.False(context.Settings.CanSave);
        });
    }

    private static CancelButton? CancelButtonOf(ConfigurationTestContext context)
    {
        CancelButton? found = null;

        RunOnUiThread(() =>
        {
            SettingsView view = CreateView(context);
            Button? button = FindCancelButton(view, context);

            if (button is not null)
            {
                found = new CancelButton(button.Visibility, button.IsEnabled, button.Command as IAsyncRelayCommand);
            }
        });

        return found;
    }

    /// <summary>El comando del botón de la pantalla, ya enlazado al ViewModel.</summary>
    private static IAsyncRelayCommand CancelCommandOf(SettingsView view, ConfigurationTestContext context)
    {
        Button? button = FindCancelButton(view, context);

        Assert.NotNull(button);
        Assert.Equal(Visibility.Visible, button!.Visibility);

        IAsyncRelayCommand? command = button.Command as IAsyncRelayCommand;

        Assert.NotNull(command);

        return command!;
    }

    /// <summary>
    /// El botón de la pantalla: se distingue del «Cancelar» de cada campo por su dueño, que es la pantalla y no
    /// un campo.
    /// </summary>
    private static Button? FindCancelButton(SettingsView view, ConfigurationTestContext context) =>
        FindVisualChildren<Button>(view)
            .FirstOrDefault(button => ReferenceEquals(button.DataContext, context.Settings)
                && button.Content as string == CancelLabel);

    /// <summary>Lo que la prueba puede leer sin tocar el control desde otro hilo.</summary>
    private readonly record struct CancelButton(Visibility Visibility, bool IsEnabled, IAsyncRelayCommand? Command);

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

    /// <summary>
    /// Ejecuta el cuerpo en un hilo STA, como hace WPF al mostrar la sección. Va por
    /// <see cref="FonPrebel.Tests.Presentation.StaTest"/> para no cargar BAML a la vez que otra prueba (S149).
    /// </summary>
    private static void RunOnUiThread(Action body) => FonPrebel.Tests.Presentation.StaTest.Run(body);

    /// <summary>
    /// Ejecuta el cuerpo en un hilo STA con su bucle de mensajes: así el botón de la pantalla se pulsa donde se
    /// pulsa de verdad, sobre el hilo que es dueño de los controles, y el comando puede avisar de su estado.
    /// Toma el mismo turno que las demás ejecuciones de interfaz (S149).
    /// </summary>
    private static Task RunOnUiThreadAsync(Func<Task> body) =>
        FonPrebel.Tests.Presentation.StaTest.RunWithDispatcherAsync(body);
}
