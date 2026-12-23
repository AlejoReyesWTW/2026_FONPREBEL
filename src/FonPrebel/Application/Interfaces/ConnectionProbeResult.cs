namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Resultado de una comprobación de conexión (§2.14): el estado, la duración medida en milisegundos, el
/// momento del intento, el mensaje que va al mini-log y, cuando corresponde, el motivo.
/// </summary>
/// <remarks>
/// El motivo (<see cref="Reason"/>) cumple dos papeles que la pantalla muestra igual: por qué no se pudo
/// comprobar (<see cref="ConnectionProbeStatus.Unknown"/>, por ejemplo "sin configurar") y por qué falló
/// (<see cref="ConnectionProbeStatus.Offline"/>). Una comprobación que no se hizo nunca se informa como
/// verde ni como roja: eso sería afirmar algo que no se verificó.
/// </remarks>
/// <param name="TargetKey">Clave estable del destino, para agrupar su mini-log.</param>
/// <param name="TargetName">Nombre visible del destino.</param>
/// <param name="Status">Estado resultante de la comprobación.</param>
/// <param name="DurationMilliseconds">Duración medida; nula cuando la comprobación no se hizo.</param>
/// <param name="AttemptedAtUtc">Momento del intento, en UTC.</param>
/// <param name="Message">Mensaje para el mini-log y para la tarjeta.</param>
/// <param name="Reason">Motivo del fallo o de la falta de comprobación; nulo cuando respondió.</param>
/// <param name="Hosting">
/// Dónde están alojados los archivos del destino (S52). En la versión 0.32 la 1.0.0 trabaja con rutas
/// locales, así que la sonda informa siempre <see cref="ConnectionHosting.Local"/> (S68).
/// </param>
public sealed record ConnectionProbeResult(
    string TargetKey,
    string TargetName,
    ConnectionProbeStatus Status,
    long? DurationMilliseconds,
    DateTimeOffset AttemptedAtUtc,
    string Message,
    string? Reason = null,
    ConnectionHosting Hosting = ConnectionHosting.Local)
{
    /// <summary>
    /// S166 (spec 0.61): verdadero cuando la cuenta registrada de la sesión del perfil propio no es la cuenta
    /// configurada. Sólo la comprobación del correo lo informa; es el aviso que enciende el aviso ámbar y el
    /// botón de reingreso de la tarjeta del correo en Conexiones. No bloquea nada: es un aviso.
    /// </summary>
    public bool SessionAccountMismatch { get; init; }
    /// <summary>
    /// Indica si el destino respondió (verde), siempre tras una comprobación real. Una respuesta lenta
    /// sigue siendo una respuesta: no hay un estado intermedio (S44).
    /// </summary>
    public bool Responded => Status is ConnectionProbeStatus.Online;

    /// <summary>Resultado de una comprobación que no se pudo hacer, con su motivo.</summary>
    public static ConnectionProbeResult Unchecked(
        string targetKey,
        string targetName,
        DateTimeOffset attemptedAtUtc,
        string reason,
        string message,
        ConnectionHosting hosting = ConnectionHosting.Local)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        return new ConnectionProbeResult(
            targetKey,
            targetName,
            ConnectionProbeStatus.Unknown,
            DurationMilliseconds: null,
            attemptedAtUtc,
            message,
            reason,
            hosting);
    }

    /// <summary>Resultado de una comprobación en curso, sólo para la pantalla.</summary>
    public static ConnectionProbeResult Checking(string targetKey, string targetName, DateTimeOffset attemptedAtUtc) =>
        new(targetKey, targetName, ConnectionProbeStatus.Checking, null, attemptedAtUtc, "Comprobando…");

    /// <summary>Resultado de una comprobación que respondió.</summary>
    public static ConnectionProbeResult Online(
        string targetKey,
        string targetName,
        DateTimeOffset attemptedAtUtc,
        long durationMilliseconds,
        string message,
        ConnectionHosting hosting = ConnectionHosting.Local)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(durationMilliseconds);

        return new ConnectionProbeResult(
            targetKey,
            targetName,
            ConnectionProbeStatus.Online,
            durationMilliseconds,
            attemptedAtUtc,
            message,
            Reason: null,
            hosting);
    }

    /// <summary>Resultado de una comprobación que no respondió, con el motivo concreto.</summary>
    public static ConnectionProbeResult Offline(
        string targetKey,
        string targetName,
        DateTimeOffset attemptedAtUtc,
        long? durationMilliseconds,
        string reason,
        string message,
        ConnectionHosting hosting = ConnectionHosting.Local)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        if (durationMilliseconds is long value)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
        }

        return new ConnectionProbeResult(
            targetKey,
            targetName,
            ConnectionProbeStatus.Offline,
            durationMilliseconds,
            attemptedAtUtc,
            message,
            reason,
            hosting);
    }

    /// <summary>
    /// Resultado rojo a partir de una excepción no controlada: la sonda se rompió, así que tampoco hay
    /// confirmación de que el destino responda y se informa el motivo en lenguaje del analista.
    /// </summary>
    public static ConnectionProbeResult Failed(
        string targetKey,
        string targetName,
        DateTimeOffset attemptedAtUtc,
        Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        string reason = $"error al comprobar: {exception.Message}";

        return Offline(
            targetKey,
            targetName,
            attemptedAtUtc,
            durationMilliseconds: null,
            reason,
            $"No responde: {reason}.");
    }
}

/// <summary>
/// Dónde están alojados los archivos de un destino comprobado (S52). S68 (versión 0.32) retiró SharePoint:
/// la 1.0.0 trabaja con rutas locales, así que el único valor es <see cref="Local"/>.
/// </summary>
public enum ConnectionHosting
{
    /// <summary>Los archivos viven en el equipo o en una unidad local.</summary>
    Local,
}
