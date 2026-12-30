using CommunityToolkit.Mvvm.ComponentModel;
using FonPrebel.Domain.ValueObjects;
using FonPrebel.Presentation.ViewModels.Execution;
using Serilog;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// S182 (T130): el cronómetro general de la corrida. Corre mientras la corrida está en curso y se congela al
/// terminar —completada, detenida o cancelada—; el temporizador se suelta al salir de la vista y al cerrarla.
/// </summary>
public sealed partial class ExecutionViewModel
{
    private readonly object _runClockSync = new();
    private Timer? _runClockTimer;
    private TimeSpan _runElapsedAccumulated;
    private DateTime? _runClockSegmentStartedAtUtc;

    /// <summary>Tiempo general de la corrida en formato hh:mm:ss.</summary>
    [ObservableProperty]
    private string _runElapsedText = ElapsedTimeText.Format(TimeSpan.Zero);

    /// <summary>Reloj inyectable para las pruebas; en la aplicación es la hora UTC.</summary>
    internal Func<DateTime> RunClock { get; set; } = () => DateTime.UtcNow;

    /// <summary>Periodo del temporizador de pantalla; inyectable en pruebas (cero lo desactiva).</summary>
    internal TimeSpan RunClockInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Vuelve el cronómetro a cero al empezar una corrida nueva.</summary>
    private void ResetRunClock()
    {
        lock (_runClockSync)
        {
            _runElapsedAccumulated = TimeSpan.Zero;
            _runClockSegmentStartedAtUtc = null;
        }

        RunElapsedText = ElapsedTimeText.Format(TimeSpan.Zero);
        StopRunClockTimer();
    }

    /// <summary>Arranca o congela el cronómetro según el estado de la corrida.</summary>
    private void OnRunClockActiveChanged(bool active)
    {
        if (active)
        {
            StartRunClockSegment();
        }
        else
        {
            PauseRunClock();
        }
    }

    private void StartRunClockSegment()
    {
        if (_disposed)
        {
            return;
        }

        TimeSpan elapsed;

        lock (_runClockSync)
        {
            _runClockSegmentStartedAtUtc ??= RunClock();
            elapsed = CurrentElapsedLocked();
        }

        RunElapsedText = ElapsedTimeText.Format(elapsed);
        StartRunClockTimer();
    }

    private void PauseRunClock()
    {
        TimeSpan elapsed;

        lock (_runClockSync)
        {
            elapsed = _runClockSegmentStartedAtUtc is null ? _runElapsedAccumulated : CurrentElapsedLocked();
            _runElapsedAccumulated = elapsed;
            _runClockSegmentStartedAtUtc = null;
        }

        RunElapsedText = ElapsedTimeText.Format(elapsed);
        StopRunClockTimer();
    }

    private TimeSpan CurrentElapsedLocked()
    {
        TimeSpan elapsed = _runElapsedAccumulated;

        if (_runClockSegmentStartedAtUtc is DateTime started)
        {
            TimeSpan segment = RunClock() - started;

            if (segment > TimeSpan.Zero)
            {
                elapsed += segment;
            }
        }

        return elapsed;
    }

    /// <summary>Actualiza el texto con el reloj; lo llama el temporizador y las pruebas.</summary>
    internal void TickRunClock()
    {
        if (_disposed)
        {
            return;
        }

        TimeSpan? elapsed = null;

        lock (_runClockSync)
        {
            if (_runClockSegmentStartedAtUtc is not null)
            {
                elapsed = CurrentElapsedLocked();
            }
        }

        if (elapsed is TimeSpan value)
        {
            RunElapsedText = ElapsedTimeText.Format(value);
        }
    }

    private void StartRunClockTimer()
    {
        lock (_runClockSync)
        {
            if (_disposed || RunClockInterval <= TimeSpan.Zero)
            {
                return;
            }

            _runClockTimer ??= new Timer(_ => OnRunClockTick(), null, Timeout.Infinite, Timeout.Infinite);

            try
            {
                _runClockTimer.Change(RunClockInterval, RunClockInterval);
            }
            catch (ObjectDisposedException)
            {
                // La vista se cerró al mismo tiempo: no queda nada que actualizar.
            }
        }
    }

    /// <summary>Detiene y suelta el temporizador; conserva el tiempo ya medido.</summary>
    internal void StopRunClockTimer()
    {
        lock (_runClockSync)
        {
            _runClockTimer?.Dispose();
            _runClockTimer = null;
        }
    }

    /// <summary>Al volver a la vista, reanuda el temporizador si la corrida sigue en curso.</summary>
    internal void ResumeRunClockTimerIfActive()
    {
        bool active;

        lock (_runClockSync)
        {
            active = _runClockSegmentStartedAtUtc is not null;
        }

        if (active)
        {
            StartRunClockTimer();
        }
    }

    private void OnRunClockTick()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            SynchronizationContext? context = _uiContext;

            if (context is not null && SynchronizationContext.Current != context)
            {
                context.Post(_ => TickRunClock(), null);

                return;
            }

            TickRunClock();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Warning("Ejecución: no se pudo actualizar el cronómetro — {Motivo}", exception.Message);
        }
    }

    /// <summary>
    /// S182: la duración del lote para el informe. Primero usa el fin guardado de la última ejecución; si la
    /// corrida aún no lo ha guardado, mide desde el inicio de la corrida hasta este momento.
    /// </summary>
    private async Task<TimeSpan?> ResolveReportDurationAsync(int batchId, RunBatchRecorder recorder)
    {
        if (_stateQuery is not null)
        {
            FonPrebel.Application.Interfaces.BatchStateSnapshot? snapshot = await _stateQuery
                .GetBatchAsync(batchId)
                .ConfigureAwait(true);

            if (snapshot?.LastExecution is { FinishedAtUtc: DateTime finished } last)
            {
                return ElapsedTimeText.Between(last.StartedAtUtc, finished);
            }
        }

        DateTime now = RunClock();

        return ElapsedTimeText.Between(recorder.StartedAtUtc, now);
    }
}
