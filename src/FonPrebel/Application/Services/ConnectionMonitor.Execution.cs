using FonPrebel.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Application.Services;

/// <summary>
/// Ejecución de un intento de comprobación y los ayudantes que lo rodean: traducción de errores a un
/// resultado rojo, registro en el mini-log acotado y aviso a la pantalla. Se separa del bucle para que
/// ningún archivo de código pase el límite de 400 líneas (S2).
/// </summary>
public sealed partial class ConnectionMonitor
{
    private async Task RunProbeAsync(
        TargetState state,
        bool manualCheck,
        CancellationToken cancellationToken)
    {
        // Un destino se comprueba de a uno por vez: la comprobación manual espera su turno y el ciclo
        // automático salta el destino ocupado y lo reintenta en el ciclo siguiente.
        if (manualCheck)
        {
            await state.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        else if (!await state.Gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            SetChecking(state, isChecking: true);
            NotifyUpdated();

            _logger.LogInformation("Comprobando conexión con {Destino}", state.Probe.TargetName);

            ConnectionProbeResult result;

            try
            {
                result = await state.Probe.ProbeAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                SetChecking(state, isChecking: false);
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "La comprobación de {Destino} falló con un error no controlado",
                    state.Probe.TargetName);

                result = ConnectionProbeResult.Failed(
                    state.Probe.TargetKey,
                    state.Probe.TargetName,
                    DateTimeOffset.UtcNow,
                    exception);
            }

            // A52 (S44): la decisión entre responder y fallar tiene un solo dueño en ConnectionStatePolicy. No
            // hay umbral de lentitud que aplicar, así que una respuesta lenta sigue siendo verde.
            result = ConnectionStatePolicy.Resolve(result);
            Record(state, result);
            SetChecking(state, isChecking: false);

            _logger.LogInformation(
                "Conexión con {Destino}: {Estado}. {Mensaje}",
                state.Probe.TargetName,
                result.Status,
                result.Message);
        }
        finally
        {
            state.Gate.Release();
        }
    }

    /// <summary>Intervalo vigente leído de SQLite; si no se puede leer, el confirmado por la spec.</summary>
    private async Task<TimeSpan> ResolveIntervalAsync(CancellationToken cancellationToken)
    {
        ConfigurationDurationResult read = await _configurationStore
            .ReadDurationAsync(
                AppConfigurationKeys.AutoCheckMinutes,
                ConfigurationTimeUnit.Minutes,
                cancellationToken)
            .ConfigureAwait(false);

        if (read.Succeeded && read.Value is TimeSpan configured && configured > TimeSpan.Zero)
        {
            return configured;
        }

        _logger.LogWarning(
            "No se pudo leer {Clave} ({Outcome}); se usa el intervalo confirmado por la especificación: {Intervalo}",
            AppConfigurationKeys.AutoCheckMinutes,
            read.Outcome,
            ConfirmedAutoCheckInterval);

        return ConfirmedAutoCheckInterval;
    }

    private void Record(TargetState state, ConnectionProbeResult result)
    {
        lock (_sync)
        {
            state.LastResult = result;
            state.Entries.Add(result);

            while (state.Entries.Count > MaxLogEntries)
            {
                state.Entries.RemoveAt(0);
            }
        }

        NotifyUpdated();
    }

    private void SetChecking(TargetState state, bool isChecking)
    {
        lock (_sync)
        {
            state.IsChecking = isChecking;
        }
    }

    private void PublishInterval(TimeSpan interval)
    {
        bool changed;

        lock (_sync)
        {
            changed = _interval != interval;
            _interval = interval;
        }

        if (changed)
        {
            NotifyUpdated();
        }
    }

    private void NotifyUpdated()
    {
        EventHandler? handler = Updated;
        if (handler is null)
        {
            return;
        }

        try
        {
            handler(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            // Un suscriptor roto no puede tumbar el rechequeo ni la aplicación.
            _logger.LogError(exception, "Un suscriptor del rechequeo de conexiones falló");
        }
    }
}
