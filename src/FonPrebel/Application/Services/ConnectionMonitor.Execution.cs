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
        // S172: con el interruptor «Verificar la conexión automáticamente» apagado el ciclo automático no
        // comprueba (así no se abre Edge cada intervalo con la sesión confirmada y vigente); la comprobación
        // manual del botón «Comprobar conexión» y la del envío siguen. Sin valor guardado queda encendido:
        // es el valor que el spec confirma (§2.9.1 y S172).
        if (!manualCheck && !await AutoCheckEnabledAsync(cancellationToken).ConfigureAwait(false))
        {
            _logger.LogInformation(
                "Verificación automática desactivada en Configuración: no se comprueba {Destino}.",
                state.Probe.TargetName);

            return;
        }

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

            string? account = await ReadAccountAsync(state.Probe, cancellationToken).ConfigureAwait(false);

            // S71 (spec 0.33): la línea de arranque del chequeo del correo nombra la cuenta que se valida.
            if (account is null)
            {
                _logger.LogInformation("Comprobando conexión con {Destino}", state.Probe.TargetName);
            }
            else
            {
                _logger.LogInformation(
                    "Comprobando conexión con {Destino} de la cuenta {Cuenta}",
                    state.Probe.TargetName,
                    account);
            }

            ConnectionProbeResult result;

            try
            {
                // S172: la sonda recibe si la comprobación es automática o manual, para que la del correo
                // decida el atajo del estado guardado; las demás sondas siguen su camino de siempre.
                result = await state.Probe.ProbeAsync(!manualCheck, cancellationToken).ConfigureAwait(false);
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

    /// <summary>
    /// Cuenta que la sonda de correo va a validar, si la sabe antes de comprobar (S71). Si la sonda no la
    /// informa o no se puede leer, la línea de arranque sale como siempre y la comprobación sigue igual.
    /// </summary>
    private async Task<string?> ReadAccountAsync(IConnectionProbe probe, CancellationToken cancellationToken)
    {
        if (probe is not IEmailAccountProbe described)
        {
            return null;
        }

        try
        {
            string? account = await described.ReadAccountAsync(cancellationToken).ConfigureAwait(false);

            return string.IsNullOrWhiteSpace(account) ? null : account.Trim();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(
                exception,
                "No se pudo leer la cuenta del chequeo de {Destino}",
                probe.TargetName);

            return null;
        }
    }

    /// <summary>
    /// S172: verdadero cuando la verificación automática está encendida en Configuración. Sin valor guardado
    /// —o sin poder leer la clave— queda encendida, que es el valor que el spec confirma.
    /// </summary>
    private async Task<bool> AutoCheckEnabledAsync(CancellationToken cancellationToken)
    {
        ConfigurationBoolResult read = await _configurationStore
            .ReadBoolAsync(AppConfigurationKeys.AutoCheckEnabled, cancellationToken)
            .ConfigureAwait(false);

        return read.Succeeded ? read.Value ?? true : true;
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
