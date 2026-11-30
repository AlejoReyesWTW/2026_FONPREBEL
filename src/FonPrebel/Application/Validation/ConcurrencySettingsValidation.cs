namespace FonPrebel.Application.Validation;

/// <summary>
/// Reglas de intervalos de la configuración (§1.3 del diseño de configuración). El único parámetro que
/// queda es el intervalo de verificación automática, cuyo valor confirmado por el spec es 2 minutos.
/// </summary>
/// <remarks>
/// A42 (S35) retiró el umbral de conexión lenta y los dos contadores de trabajadores: los campos no
/// existen en la pantalla y sus claves dejaron de estar registradas.
/// </remarks>
public static class ConcurrencySettingsValidation
{
    /// <summary>Nombre visible del intervalo de verificación automática.</summary>
    public const string AutoCheckParameter = "Intervalo de verificación automática";

    private const string AutoCheckRequirement = "un número entero positivo en minutos";

    /// <summary>El intervalo de verificación automática es un entero positivo en minutos.</summary>
    public static ValidationResult ValidateAutoCheckMinutes(string? value) =>
        NumericText.ValidateInteger(AutoCheckParameter, value, 1, int.MaxValue, AutoCheckRequirement);
}
