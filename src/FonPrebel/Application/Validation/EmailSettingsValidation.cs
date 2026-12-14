using System.Net.Mail;

namespace FonPrebel.Application.Validation;

/// <summary>
/// Reglas de la tarjeta «Correo y credenciales» (§2.9.3, spec 0.31). El servidor, el puerto, la seguridad de
/// la conexión, el remitente y el tiempo de espera por envío se retiraron en la versión 0.31 (§2.9.3 r5):
/// con Edge y Outlook web no hay SMTP que configurar.
/// </summary>
public static class EmailSettingsValidation
{
    /// <summary>Nombre visible de la cuenta de correo.</summary>
    public const string AccountParameter = "Correo";

    /// <summary>Nombre visible de la contraseña.</summary>
    public const string PasswordParameter = "Contraseña";

    /// <summary>Motivo cuando el correo escrito no tiene formato de dirección.</summary>
    public const string InvalidAddressMotive = "no es una dirección de correo válida.";

    /// <summary>
    /// §2.9.3 r1: el correo vacío es válido —sin correo no hay envío, pero el resto del proceso corre— y un
    /// valor escrito debe tener formato de dirección de correo (§2.9.2 r16).
    /// </summary>
    public static ValidationResult ValidateAccount(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return ValidationResult.Valid;
        }

        return IsEmailAddress(value.Trim())
            ? ValidationResult.Valid
            : ValidationResult.Invalid(AccountParameter, InvalidAddressMotive);
    }

    /// <summary>§2.9.3 r1: la contraseña vacía es válida y no se le impone ninguna regla de formato.</summary>
    public static ValidationResult ValidatePassword(string? value) => ValidationResult.Valid;

    private static bool IsEmailAddress(string value)
    {
        try
        {
            MailAddress address = new(value);

            return string.Equals(address.Address, value, StringComparison.OrdinalIgnoreCase);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
