using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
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
        context.SeedCredential("contrasena-de-prueba");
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
        context.SeedCredential("contrasena-de-prueba");
        await context.LoadAsync();
        await context.FillAndSaveAsync();

        context.Settings.Email.Host.Value = "smtp.otro.test";
        await context.Settings.Email.Host.PendingValidation;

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
        context.SeedCredential("contrasena-de-prueba");
        await context.LoadAsync();
        await context.FillAndSaveAsync();

        context.Settings.Email.Host.Value = "smtp.otro.test";
        context.Settings.Output.Folder.Value = context.Database.Paths.Root;

        await context.Settings.Email.Host.PendingValidation;
        await context.Settings.Output.Folder.PendingValidation;

        Assert.True(context.Settings.CanSave);
        Assert.True(context.Settings.Email.Host.HasValueChanged);
        Assert.True(context.Settings.Output.Folder.HasValueChanged);

        int writes = context.WriteCount;

        await RunOnUiThreadAsync(async () =>
        {
            IAsyncRelayCommand cancel = CancelCommandOf(CreateView(context), context);

            await cancel.ExecuteAsync(null);

            Assert.Equal("smtp.ejemplo.test", context.Settings.Email.Host.Value);
            Assert.Equal(context.OutputFolder, context.Settings.Output.Folder.Value);
            Assert.False(context.Settings.Email.Host.HasValueChanged);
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

    /// <summary>Un segundo Cancelar con todo descartado no vuelve a escribir ni habilita Guardar.</summary>
    [Fact]
    public async Task Cancelling_twice_keeps_the_saved_values_and_enables_nothing()
    {
        using ConfigurationTestContext context = new();
        context.SeedCredential("contrasena-de-prueba");
        await context.LoadAsync();
        await context.FillAndSaveAsync();

        context.Settings.Email.Host.Value = "smtp.otro.test";
        await context.Settings.Email.Host.PendingValidation;

        await RunOnUiThreadAsync(async () =>
        {
            IAsyncRelayCommand cancel = CancelCommandOf(CreateView(context), context);

            await cancel.ExecuteAsync(null);

            Assert.Equal("smtp.ejemplo.test", context.Settings.Email.Host.Value);
            Assert.False(context.Settings.CanSave);

            context.Settings.Email.Host.Value = "smtp.otro.test";
            await context.Settings.Email.Host.PendingValidation;

            await cancel.ExecuteAsync(null);

            Assert.Equal("smtp.ejemplo.test", context.Settings.Email.Host.Value);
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

    /// <summary>
    /// Ejecuta el cuerpo en un hilo STA con su bucle de mensajes: así el botón de la pantalla se pulsa donde se
    /// pulsa de verdad, sobre el hilo que es dueño de los controles, y el comando puede avisar de su estado.
    /// </summary>
    private static async Task RunOnUiThreadAsync(Func<Task> body)
    {
        Exception? failure = null;
        TaskCompletionSource finished = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Thread thread = new(() =>
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));

            try
            {
                Task work = body();

                work.ContinueWith(
                    _ => dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal),
                    TaskScheduler.Default);

                Dispatcher.Run();

                work.GetAwaiter().GetResult();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                finished.TrySetResult();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Task completed = await Task.WhenAny(finished.Task, Task.Delay(TimeSpan.FromSeconds(30)));

        Assert.Same(finished.Task, completed);

        if (failure is not null)
        {
            throw failure;
        }
    }
}
