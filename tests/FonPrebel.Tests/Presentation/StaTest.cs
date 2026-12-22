using System.Runtime.ExceptionServices;
using System.Windows.Threading;

namespace FonPrebel.Tests.Presentation;

/// <summary>
/// Ejecuta código de WPF en su propio hilo STA, que es el único apartamento donde se pueden crear
/// elementos de interfaz. La excepción del hilo, si la hay, se vuelve a lanzar en el hilo de la prueba
/// para que el fallo se vea como un fallo de la prueba y no como un bloqueo silencioso.
/// </summary>
internal static class StaTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// El turno de las ejecuciones: una sola a la vez. Es un semáforo y no un candado porque
    /// <see cref="RunWithDispatcherAsync"/> lo sostiene mientras espera tareas (S149).
    /// </summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static void Run(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Run<object?>(() =>
        {
            action();
            return null;
        });
    }

    public static T Run<T>(Func<T> function)
    {
        ArgumentNullException.ThrowIfNull(function);

        // Cargar el mismo recurso compilado (BAML) desde dos hilos a la vez tropieza con una carrera dentro
        // de System.IO.Packaging y la vista no se puede construir: las ejecuciones van de a una por vez.
        Gate.Wait();

        try
        {
            return RunOnce(function);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// Ejecuta en un hilo STA con su bucle de mensajes un cuerpo que espera tareas —así el botón de la pantalla
    /// se pulsa donde se pulsa de verdad, sobre el hilo dueño de los controles— tomando el mismo turno que
    /// <see cref="Run(Action)"/>: también construye vistas, así que tampoco puede cargar BAML a la vez que otra
    /// prueba (S149).
    /// </summary>
    /// <param name="body">Cuerpo que corre en el hilo de interfaz; puede esperar tareas.</param>
    public static async Task RunWithDispatcherAsync(Func<Task> body)
    {
        ArgumentNullException.ThrowIfNull(body);

        await Gate.WaitAsync().ConfigureAwait(false);

        try
        {
            await RunWithDispatcherOnceAsync(body).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task RunWithDispatcherOnceAsync(Func<Task> body)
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
        thread.IsBackground = true;
        thread.Start();

        Task completed = await Task.WhenAny(finished.Task, Task.Delay(Timeout)).ConfigureAwait(false);

        if (completed != finished.Task)
        {
            throw new TimeoutException("La operación de interfaz no terminó dentro del tiempo esperado.");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static T RunOnce<T>(Func<T> function)
    {
        T result = default!;
        ExceptionDispatchInfo? failure = null;

        Thread thread = new(() =>
        {
            try
            {
                result = function();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();

        if (!thread.Join(Timeout))
        {
            throw new TimeoutException("La operación de interfaz no terminó dentro del tiempo esperado.");
        }

        failure?.Throw();

        return result;
    }
}
