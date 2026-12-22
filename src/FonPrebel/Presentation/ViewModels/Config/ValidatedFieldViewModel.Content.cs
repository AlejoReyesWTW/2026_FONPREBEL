using CommunityToolkit.Mvvm.ComponentModel;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// S154: la segunda comprobación de un campo de ruta, la que mira el <b>contenido</b> del libro y no sólo que la
/// ruta exista. El campo sigue siendo válido por su ruta y, además, tiene que ser el libro que le toca: el
/// Consolidado 1 es el Excel anual con los importes y el Consolidado 2 es la planilla que se rellena.
/// </summary>
/// <remarks>
/// <para>
/// Va aparte de la comprobación de ruta porque no sale del valor del campo solo: depende del otro libro y de las
/// dos hojas elegidas. Por eso el hallazgo se publica en <see cref="ContentError"/> y no como resultado de la
/// regla del campo, y se conserva cuando el indicador se limpia al guardar o al cancelar.
/// </para>
/// <para>
/// Vive en su propio archivo parcial para no pasar el tope de 400 líneas que fija S2.
/// </para>
/// </remarks>
public sealed partial class ValidatedFieldViewModel
{
    /// <summary>S154: motivo por el que la comprobación por contenido rechaza este campo; vacío si no hay hallazgo.</summary>
    [ObservableProperty]
    private string _contentError = string.Empty;

    /// <summary>S154: hay un hallazgo de contenido que invalida el campo.</summary>
    public bool HasContentError => ContentError.Length > 0;

    /// <summary>
    /// Anexo E y S154: el valor pasa su comprobación de ruta y la comprobación por contenido no tiene nada que
    /// objetar. Es lo que leen el gate de INICIAR, el rechazo del guardado y la marca verde del campo.
    /// </summary>
    public bool IsValid => ValueIsValid && !HasContentError;

    /// <summary>
    /// S34 (A41) y S154: lo que se muestra bajo el campo. Un opcional vacío no repite el "es obligatorio" de su
    /// regla: queda como pendiente amarillo, que es lo que la pantalla informa. Un hallazgo de contenido manda
    /// sobre el mensaje de la ruta, que sigue en verde o vacío.
    /// </summary>
    public string ShownMessage => HasContentError
        ? ContentError
        : !IsRequired && !IsFilled ? OptionalPendingMessage : Message;

    /// <summary>
    /// §2.9.2 r17: motivo de la comprobación sin repetir el nombre del campo, que la pantalla compone con
    /// la etiqueta para nombrar cada campo que impide guardar.
    /// </summary>
    public string Motive => HasContentError ? ContentError : StripLabel(Message);

    /// <summary>El valor cambió de veredicto en su comprobación de ruta: el campo entero cambia con él.</summary>
    partial void OnValueIsValidChanged(bool value) => NotifyValidityChanged();

    /// <summary>S154: apareció o se levantó el hallazgo de contenido.</summary>
    partial void OnContentErrorChanged(string value)
    {
        OnPropertyChanged(nameof(HasContentError));
        OnPropertyChanged(nameof(ShownMessage));
        OnPropertyChanged(nameof(Motive));
        NotifyValidityChanged();
    }

    /// <summary>Todo lo que la pantalla y el gate leen depende de <see cref="IsValid"/>.</summary>
    private void NotifyValidityChanged()
    {
        OnPropertyChanged(nameof(IsValid));
        OnPropertyChanged(nameof(IsBlocking));
        OnPropertyChanged(nameof(IsMissing));
        OnPropertyChanged(nameof(ShowsError));
        OnPropertyChanged(nameof(ShowsWarning));
        OnPropertyChanged(nameof(ShowsSuccess));
        OnPropertyChanged(nameof(ShowsPending));
    }
}
