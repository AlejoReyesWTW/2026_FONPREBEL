using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Validation;
using Serilog;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Anexo E: un campo con su propia validación. Mientras valida muestra un indicador de progreso de 16 px;
/// al terminar queda en verde o en rojo con el mensaje concreto que trae el nombre del parámetro, y
/// cada cambio vuelve a validar desde cero.
/// </summary>
/// <remarks>
/// <see cref="IsValid"/> dice si el valor pasa su comprobación; el gate de INICIAR exige además
/// <see cref="IsFilled"/>, porque un obligatorio vacío no es un valor válido sino un pendiente
/// (§2.9.2 r16). <see cref="HasIndicator"/> es sólo la señal visual, que se limpia al guardar sin
/// invalidar el valor.
/// <para>
/// S34 (A41): <see cref="IsRequired"/> distingue los campos obligatorios —rojo, como siempre— de los que
/// no son requisito para el primer proceso, que se muestran en amarillo y nunca bloquean INICIAR.
/// </para>
/// </remarks>
public sealed partial class ValidatedFieldViewModel : ObservableObject
{
    /// <summary>
    /// §2.9.2 r18: tiempo mínimo que el indicador queda visible. Una comprobación que termina antes de
    /// que el usuario alcance a verla no comunica nada.
    /// </summary>
    public static readonly TimeSpan DefaultMinimumIndicatorDuration = TimeSpan.FromMilliseconds(800);

    /// <summary>
    /// S34 (A41): texto de un campo opcional que quedó vacío. No es un error y no repite "es obligatorio",
    /// porque el primer proceso corre sin completarlo.
    /// </summary>
    public const string OptionalPendingMessage = "opcional: no es requisito para iniciar el primer proceso.";

    private readonly Func<string?, ValidationResult> _validate;
    private readonly TimeSpan _minimumIndicatorDuration;

    /// <summary>
    /// S149 (T96): cuántas veces se limpiaron los indicadores de este campo. Cada limpieza abre una generación
    /// nueva, y una comprobación que termina después de esa limpieza ya no vuelve a pintar la marca: sigue
    /// dejando el estado semántico del campo al día, pero no reabre el indicador que la pantalla cerró.
    /// </summary>
    private int _indicatorGeneration;

    [ObservableProperty]
    private string _value = string.Empty;

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    private bool _isValidating;

    [ObservableProperty]
    private bool _isValid;

    [ObservableProperty]
    private bool _hasIndicator;

    [ObservableProperty]
    private string _message = string.Empty;

    /// <summary>Crea el campo con su regla de validación.</summary>
    /// <param name="label">Nombre visible del parámetro; también encabeza el mensaje de error.</param>
    /// <param name="validate">Regla que decide si el valor es aceptable.</param>
    /// <param name="isEnabled">Falso para los campos que el diseño deshabilita.</param>
    /// <param name="hint">Texto de ayuda opcional.</param>
    /// <param name="minimumIndicatorDuration">
    /// Tiempo mínimo que el indicador permanece visible (§2.9.2 r18); <c>null</c> usa el valor por omisión.
    /// </param>
    /// <param name="isRequired">
    /// Verdadero para los campos obligatorios; falso para los opcionales de S34, que se marcan en amarillo y
    /// no bloquean el inicio del primer proceso.
    /// </param>
    public ValidatedFieldViewModel(
        string label,
        Func<string?, ValidationResult> validate,
        bool isEnabled = true,
        string? hint = null,
        TimeSpan? minimumIndicatorDuration = null,
        bool isRequired = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(validate);

        Label = label;
        Hint = hint ?? string.Empty;
        IsEnabled = isEnabled;
        IsRequired = isRequired;
        _validate = validate;
        _minimumIndicatorDuration = minimumIndicatorDuration ?? DefaultMinimumIndicatorDuration;
        PendingValidation = Task.CompletedTask;
    }

    /// <summary>Nombre visible del parámetro.</summary>
    public string Label { get; }

    /// <summary>S34: verdadero si el campo es requisito para poder iniciar el primer proceso.</summary>
    public bool IsRequired { get; }

    /// <summary>
    /// §2.9.2 r7: obligatoriedad condicional. Un campo opcional que otro control vuelve obligatorio —el texto
    /// del proxy mientras su interruptor está encendido— sigue en amarillo, pero cierra INICIAR mientras su
    /// comprobación no pase. Se asigna una sola vez, al crear el campo.
    /// </summary>
    public Func<bool>? RequiredWhen { get; set; }

    /// <summary>Verdadero si el campo exige un valor válido en este momento para poder iniciar el proceso.</summary>
    public bool IsRequirementActive => IsRequired || RequiredWhen?.Invoke() == true;

    /// <summary>Texto de ayuda opcional.</summary>
    public string Hint { get; }

    /// <summary>Se dispara cada vez que termina una validación.</summary>
    public event EventHandler? ValidationCompleted;

    /// <summary>Última validación en curso, para que las pruebas puedan esperarla.</summary>
    public Task PendingValidation { get; private set; }

    /// <summary>Resultado de la última validación terminada.</summary>
    public ValidationResult LastResult { get; private set; } = ValidationResult.Valid;

    /// <summary>Valor con el que el campo quedó almacenado en la base (§2.9.2 r10).</summary>
    public string StoredValue { get; private set; } = string.Empty;

    /// <summary>§2.9.2 r10: indica si el valor difiere del almacenado.</summary>
    public bool HasValueChanged => !string.Equals(Value, StoredValue, StringComparison.Ordinal);

    /// <summary>§2.9.2 r14: mientras no se habilite el lápiz, el campo se muestra en sólo lectura.</summary>
    public bool IsReadOnly => !IsEditing;

    /// <summary>§2.9.2 r14: el lápiz sólo está disponible en los campos habilitados y fuera de edición.</summary>
    public bool CanBeginEdit => IsEnabled && !IsEditing;

    /// <summary>§2.9.2 r14: habilita la edición de este campo y sólo de este.</summary>
    [RelayCommand]
    private void BeginEdit()
    {
        if (!CanBeginEdit)
        {
            return;
        }

        IsEditing = true;
    }

    /// <summary>§2.9.2 r14: cancela la edición y devuelve el valor almacenado.</summary>
    [RelayCommand]
    private void CancelEdit()
    {
        Value = StoredValue;
        IsEditing = false;
    }

    /// <summary>Fija el valor almacenado tras cargar o guardar y deja el campo en sólo lectura.</summary>
    public void AcceptStoredValue()
    {
        StoredValue = Value;
        IsEditing = false;
        OnPropertyChanged(nameof(HasValueChanged));
    }

    /// <summary>§2.9.2 r16: verdadero cuando el campo tiene un valor escrito.</summary>
    public bool IsFilled => !string.IsNullOrWhiteSpace(Value);

    /// <summary>
    /// §2.9.2 r16: verdadero cuando un valor <em>escrito</em> no pasa su comprobación. Es lo único que
    /// impide guardar; un campo vacío es un pendiente y no un bloqueo.
    /// </summary>
    public bool IsBlocking => IsFilled && !IsValid && !IsValidating;

    /// <summary>§2.9.2 r16: obligatorio todavía sin completar; cuenta como configuración incompleta.</summary>
    public bool IsMissing => !IsFilled && !IsValid;

    /// <summary>
    /// Anexo E: el campo se muestra en rojo mientras no esté completo y comprobado. Un campo vacío no
    /// impide guardar (§2.9.2 r16), pero sí se señala en rojo para que el analista vea de un vistazo qué
    /// le falta. Antes el rojo estaba atado a <see cref="IsBlocking"/>, así que un obligatorio vacío no
    /// se señalaba y un campo opcional vacío llegaba a mostrarse en verde.
    /// S34 (A41): sólo los campos obligatorios se pintan en rojo.
    /// </summary>
    public bool ShowsError => HasIndicator && !IsValidating && IsRequired && !(IsValid && IsFilled);

    /// <summary>
    /// S34 (A41): el campo opcional se muestra en amarillo mientras no esté completo y comprobado. Nunca
    /// pinta rojo ni bloquea INICIAR, porque el primer proceso corre sin él.
    /// </summary>
    public bool ShowsWarning => HasIndicator && !IsRequired && !(IsValid && IsFilled);

    /// <summary>
    /// S34 (A41): lo que se muestra bajo el campo. Un opcional vacío no repite el "es obligatorio" de su
    /// regla: queda como pendiente amarillo, que es lo que la pantalla informa.
    /// </summary>
    public string ShownMessage => !IsRequired && !IsFilled ? OptionalPendingMessage : Message;

    /// <summary>§2.9.2 r16: indica si el campo muestra el motivo en tono neutro por estar sin completar.</summary>
    public bool ShowsPending => HasIndicator && IsMissing;

    /// <summary>Anexo E: verde sólo cuando el campo está completo y su comprobación pasó.</summary>
    public bool ShowsSuccess => HasIndicator && IsValid && IsFilled;

    /// <summary>
    /// §2.9.2 r17: motivo de la comprobación sin repetir el nombre del campo, que la pantalla compone con
    /// la etiqueta para nombrar cada campo que impide guardar.
    /// </summary>
    public string Motive => StripLabel(Message);

    /// <summary>Valida el valor actual y actualiza el estado visible.</summary>
    public async Task RevalidateAsync()
    {
        IsValid = false;
        IsValidating = true;

        string current = Value;

        // S149: la generación se toma al arrancar. Si la pantalla limpia los indicadores mientras esta
        // comprobación está en vuelo —Guardar o Cancelar con la comprobación en curso—, el resultado ya no
        // pinta la marca (ver ClearIndicator y Apply).
        int generation = Volatile.Read(ref _indicatorGeneration);

        // §2.9.2 r18: el indicador arranca con la comprobación, así una comprobación instantánea también se ve.
        Task minimumIndicator = Task.Delay(_minimumIndicatorDuration);

        try
        {
            ValidationResult result = await Task.Run(() => Validate(current)).ConfigureAwait(true);
            await minimumIndicator.ConfigureAwait(true);

            if (!string.Equals(Value, current, StringComparison.Ordinal))
            {
                return;
            }

            // S17 y §2.9.2 r18: cada comprobación que llega a su resultado deja una línea en la bitácora.
            // Es la huella que permite saber si el campo se comprobó sin depender de haber visto el
            // indicador, que dura menos de un segundo. Se registra sólo el resultado asentado: las
            // comprobaciones que el analista invalida escribiendo siguen sin escribir nada.
            Log.Information(
                "Comprobación de {Campo}: {Resultado}",
                Label,
                result.IsValid ? "correcta" : result.Message);

            Apply(result, generation);
        }
        finally
        {
            if (string.Equals(Value, current, StringComparison.Ordinal))
            {
                IsValidating = false;
            }
        }
    }

    /// <summary>Limpia el indicador visual sin cambiar el resultado semántico (Anexo E, estado guardado).</summary>
    /// <remarks>
    /// S149 (T96): además abre una generación nueva, para que una comprobación que termine después de esta
    /// limpieza no vuelva a pintar la marca. Lo que el campo necesita saber —si el valor sirve— lo sigue
    /// actualizando igual: sólo la marca visual queda cancelada.
    /// </remarks>
    public void ClearIndicator()
    {
        Interlocked.Increment(ref _indicatorGeneration);
        HasIndicator = false;
        Message = string.Empty;
    }

    /// <summary>
    /// Vuelve a comprobar el valor cuando cambió la regla y no el valor (§2.9.2 r7: el interruptor del proxy
    /// encendido vuelve obligatorio su texto). Deja la comprobación observable en <see cref="PendingValidation"/>.
    /// </summary>
    public void RevalidateOnRuleChange() => PendingValidation = RevalidateAsync();

    partial void OnValueChanged(string value)
    {
        IsValid = false;
        OnPropertyChanged(nameof(HasValueChanged));
        OnPropertyChanged(nameof(IsFilled));
        OnPropertyChanged(nameof(IsBlocking));
        OnPropertyChanged(nameof(IsMissing));
        OnPropertyChanged(nameof(ShowsError));
        OnPropertyChanged(nameof(ShowsWarning));
        OnPropertyChanged(nameof(ShowsPending));
        OnPropertyChanged(nameof(ShownMessage));
        PendingValidation = RevalidateAsync();
    }

    partial void OnIsEditingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsReadOnly));
        OnPropertyChanged(nameof(CanBeginEdit));
    }

    partial void OnIsEnabledChanged(bool value) => OnPropertyChanged(nameof(CanBeginEdit));

    partial void OnIsValidChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowsError));
        OnPropertyChanged(nameof(ShowsWarning));
        OnPropertyChanged(nameof(ShowsSuccess));
        OnPropertyChanged(nameof(ShowsPending));
        OnPropertyChanged(nameof(IsBlocking));
        OnPropertyChanged(nameof(IsMissing));
    }

    partial void OnIsValidatingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsBlocking));
        OnPropertyChanged(nameof(ShowsError));
    }

    partial void OnHasIndicatorChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowsError));
        OnPropertyChanged(nameof(ShowsWarning));
        OnPropertyChanged(nameof(ShowsSuccess));
        OnPropertyChanged(nameof(ShowsPending));
    }

    partial void OnMessageChanged(string value)
    {
        OnPropertyChanged(nameof(ShowsError));
        OnPropertyChanged(nameof(Motive));
        OnPropertyChanged(nameof(ShownMessage));
    }

    private ValidationResult Validate(string value)
    {
        try
        {
            return _validate(value);
        }
        catch (Exception)
        {
            // Una regla no debe tumbar la pantalla: el campo queda inválido con un motivo concreto.
            return ValidationResult.Invalid(Label, "no se pudo validar el valor.");
        }
    }

    private string StripLabel(string message)
    {
        string prefix = $"{Label}: ";

        return message.StartsWith(prefix, StringComparison.Ordinal)
            ? message[prefix.Length..].TrimEnd()
            : message;
    }

    private void Apply(ValidationResult result, int generation)
    {
        LastResult = result;
        IsValid = result.IsValid;

        // S149: si la pantalla limpió los indicadores con esta comprobación en vuelo, el resultado no los
        // vuelve a pintar. La validez del valor sí se asienta: la comprobación ocurrió y la compuerta de
        // INICIAR y el estado de la tarjeta cuentan con ella.
        if (generation == Volatile.Read(ref _indicatorGeneration))
        {
            Message = result.Message;
            HasIndicator = true;
        }

        ValidationCompleted?.Invoke(this, EventArgs.Empty);
    }
}
