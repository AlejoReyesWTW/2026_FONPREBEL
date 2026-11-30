namespace FonPrebel.Application.Validation;

/// <summary>
/// Reglas de los datos de acceso a SharePoint (§2.10.3 y Anexo G, versión 0.15): el tenant ID y el client
/// ID del registro de aplicación de Entra ID. S42 (A50) los devolvió a opcionales hasta la etapa de
/// SharePoint; la regla no cambió, sólo su obligatoriedad en la pantalla.
/// </summary>
/// <remarks>
/// No se valida un formato concreto: el spec no fija que sean GUID ni descarta otro tipo de identificador,
/// así que la comprobación se limita a lo que el spec sí exige, que es que estén cargados.
/// </remarks>
public static class SharePointSettingsValidation
{
    /// <summary>Nombre visible del tenant ID.</summary>
    public const string TenantIdParameter = "Tenant ID";

    /// <summary>Nombre visible del client ID.</summary>
    public const string ClientIdParameter = "Client ID";

    /// <summary>El tenant ID del registro de aplicación no puede quedar formado por espacios.</summary>
    public static ValidationResult ValidateTenantId(string? value) => ValidateRequired(TenantIdParameter, value);

    /// <summary>El client ID del registro de aplicación no puede quedar formado por espacios.</summary>
    public static ValidationResult ValidateClientId(string? value) => ValidateRequired(ClientIdParameter, value);

    private static ValidationResult ValidateRequired(string parameterName, string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? ValidationResult.Invalid(parameterName, "es obligatorio.")
            : ValidationResult.Valid;
}
