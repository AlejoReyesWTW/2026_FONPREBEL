using FonPrebel.Domain.Enums;

namespace FonPrebel.Domain.Entities;

/// <summary>
/// Tarjeta «Correo y credenciales» (§2.9.3, spec 0.31): la tabla <c>EmailConfiguration</c> guarda una fila
/// por cada correo que se haya puesto en la aplicación —es la trazabilidad de cuántos correos se
/// configuraron— y una sola fila activa a la vez.
/// </summary>
/// <remarks>
/// <para>
/// El índice único filtrado <c>IsActive = 1</c> garantiza que no haya dos correos activos. Al guardar un
/// correo nuevo, la fila activa anterior queda inactiva; al eliminarlo, la fila se conserva con su cuenta
/// y sin secreto.
/// </para>
/// <para>
/// El servidor, el puerto, la seguridad de la conexión y el remitente visible se retiraron en la versión
/// 0.31 (§2.9.3 r5): con Edge y Outlook web no hay SMTP que configurar. El proxy y el tiempo de espera por
/// envío viven en <see cref="AppConfiguration"/> (§2.9.1).
/// </para>
/// </remarks>
public sealed class EmailConfiguration
{
    /// <summary>Clave primaria autoincremento: una fila por cada correo puesto.</summary>
    public int Id { get; set; }

    /// <summary>Cuenta de correo (el correo con el que se ingresa a Outlook web, §2.9.3 r5).</summary>
    public string? Account { get; set; }

    /// <summary>
    /// Copia visible (CC, §2.9.3 r7 y §2.30 r17): una o varias direcciones separadas por <c>;</c> o <c>,</c>;
    /// nula o vacía cuando no se agrega copia.
    /// </summary>
    public string? Cc { get; set; }

    /// <summary>Contraseña cifrada con DPAPI <c>CurrentUser</c>: el único dato cifrado de la base.</summary>
    public byte[]? PasswordCipher { get; set; }

    /// <summary>Momento del último cambio del secreto, en UTC.</summary>
    public DateTime? PasswordUpdatedAtUtc { get; set; }

    /// <summary>Verdadero sólo en el correo activo; el índice único filtrado admite una sola fila así.</summary>
    public bool IsActive { get; set; }

    /// <summary>Estado de la sesión de Outlook (<c>ACTIVA</c> o <c>CADUCADA</c>, §2.30 r5).</summary>
    public EmailSessionState? SessionState { get; set; }

    /// <summary>Momento en que se comprobó la sesión, en UTC (§2.30 r5).</summary>
    public DateTime? SessionCheckedAtUtc { get; set; }

    /// <summary>Momento de la última actualización del registro, en UTC.</summary>
    public DateTime UpdatedAtUtc { get; set; }
}
