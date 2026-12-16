using CommunityToolkit.Mvvm.ComponentModel;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Parte de credenciales de la tarjeta «Correo y credenciales» (§2.9.3 r1 y r6, spec 0.33). Es la mitad de
/// la tarjeta que cuida la contraseña: el campo se muestra enmascarado con su botón de ojo, se edita con el
/// lápiz como los demás campos y trae la contraseña guardada para mostrarla enmascarada; al reabrir la
/// pantalla el campo avisa que hay una contraseña guardada.
/// </summary>
/// <remarks>
/// La interfaz anterior —contraseña anterior, nueva y confirmación, con alta, reemplazo y reingreso— se
/// retiró en la versión 0.31 (S67): con Edge y Outlook web la contraseña se cambia editando el campo. Acá no
/// hay ninguna propiedad que exponga el secreto guardado: sólo el campo enmascarado de la tarjeta.
/// </remarks>
public sealed partial class CredentialSettingsViewModel : ObservableObject
{
    /// <summary>Aviso del campo cuando ya hay una contraseña guardada: nunca muestra su contenido (§2.9.3 r6).</summary>
    public const string StoredHint =
        "La contraseña guardada se ve oculta; el ojo la deja ver y el lápiz permite cambiarla.";

    /// <summary>Ayuda del campo cuando todavía no hay contraseña guardada.</summary>
    public const string EmptyHint = "Opcional. Se guarda cifrada con DPAPI y nunca se muestra en claro.";

    /// <summary>Crea la mitad de credenciales sobre el campo de contraseña de la tarjeta.</summary>
    /// <param name="password">Campo enmascarado de la contraseña.</param>
    public CredentialSettingsViewModel(ValidatedFieldViewModel password)
    {
        ArgumentNullException.ThrowIfNull(password);

        Password = password;
    }

    /// <summary>Campo de contraseña: enmascarado, con lápiz y con la contraseña guardada como valor.</summary>
    public ValidatedFieldViewModel Password { get; }

    /// <summary>Verdadero si el correo activo tiene una contraseña guardada (§2.9.3 r6).</summary>
    [ObservableProperty]
    private bool _hasStoredPassword;

    /// <summary>Ayuda visible bajo el campo: explica cómo ver o cambiar la contraseña guardada, sin mostrarla.</summary>
    public string Hint => HasStoredPassword ? StoredHint : EmptyHint;

    /// <summary>Vacía lo escrito y olvida que hubiera una contraseña guardada (§2.9.3 r3).</summary>
    public void Clear()
    {
        Password.Value = string.Empty;
        HasStoredPassword = false;
    }

    partial void OnHasStoredPasswordChanged(bool value) => OnPropertyChanged(nameof(Hint));
}
