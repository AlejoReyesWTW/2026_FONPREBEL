using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Base de las secciones de la pantalla Configuración (V4). Cada sección arma sus campos,
/// los carga desde el almacén, los guarda y avisa cuando alguno cambia de estado para que el gate de
/// INICIAR se vuelva a calcular. Cada tarjeta expone además su título y su estado de plegado (A46).
/// </summary>
public abstract partial class SettingsSectionViewModel : ObservableObject
{
    private readonly List<ValidatedFieldViewModel> _fields = new();
    private readonly TimeSpan? _minimumIndicatorDuration;

    /// <summary>Crea la sección con el título de su tarjeta y el tiempo mínimo del indicador de sus campos (§2.9.2 r18).</summary>
    /// <param name="title">Título visible de la tarjeta.</param>
    /// <param name="minimumIndicatorDuration">Tiempo mínimo visible; <c>null</c> usa el valor por omisión.</param>
    /// <param name="isExpandedByDefault">Verdadero sólo para la tarjeta que arranca desplegada (A46).</param>
    protected SettingsSectionViewModel(
        string title,
        TimeSpan? minimumIndicatorDuration = null,
        bool isExpandedByDefault = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        Title = title;
        IsExpanded = isExpandedByDefault;
        _minimumIndicatorDuration = minimumIndicatorDuration;
    }

    /// <summary>Título visible de la tarjeta que muestra la sección.</summary>
    public string Title { get; }

    /// <summary>A46: estado de plegado de la tarjeta; arranca plegada salvo la lectura y completado.</summary>
    [ObservableProperty]
    private bool _isExpanded;

    /// <summary>Campos de la sección, en el orden en que se muestran.</summary>
    public IReadOnlyList<ValidatedFieldViewModel> Fields => _fields;

    /// <summary>Se dispara cuando un campo cambia su estado de validación.</summary>
    public event EventHandler? FieldStateChanged;

    /// <summary>Indica si todos los campos de la sección están validados y son válidos.</summary>
    public bool IsValid => _fields.All(field => field.IsValid && !field.IsValidating);

    /// <summary>
    /// A100: la tarjeta es obligatoria para el funcionamiento mínimo porque algún campo que muestra exige hoy
    /// un valor válido. Sale de la misma declaración que lee la compuerta de INICIAR
    /// (<see cref="ValidatedFieldViewModel.IsRequirementActive"/>), no de una lista escrita aparte.
    /// </summary>
    public bool IsMandatoryCard => IsCardMandatory(_fields);

    /// <summary>
    /// A101: la tarjeta está completa por dentro: pide al menos un valor y todos los que pide están escritos y
    /// comprobados. No se mide por lo que bloquea el inicio —un campo opcional no bloquea y aun así cuenta—
    /// sino por lo que la tarjeta pide.
    /// </summary>
    public virtual bool IsComplete => IsCardComplete(_fields);

    /// <summary>A100: una tarjeta es obligatoria si algún campo que muestra lo es en este momento.</summary>
    /// <param name="cardFields">Campos que la tarjeta muestra dentro.</param>
    public static bool IsCardMandatory(IEnumerable<ValidatedFieldViewModel> cardFields)
    {
        ArgumentNullException.ThrowIfNull(cardFields);

        return cardFields.Any(field => field.IsRequirementActive);
    }

    /// <summary>
    /// A101: una tarjeta está completa cuando pide al menos un valor y todos los que pide —los campos
    /// habilitados— están escritos, comprobados y fuera de comprobación. Un campo deshabilitado no pide nada.
    /// </summary>
    /// <param name="cardFields">Campos que la tarjeta muestra dentro.</param>
    public static bool IsCardComplete(IEnumerable<ValidatedFieldViewModel> cardFields)
    {
        ArgumentNullException.ThrowIfNull(cardFields);

        ValidatedFieldViewModel[] asked = cardFields.Where(field => field.IsEnabled).ToArray();

        return asked.Length > 0 && asked.All(field => field.IsFilled && field.IsValid && !field.IsValidating);
    }

    /// <summary>A46: el control de la cabecera pliega o despliega esta tarjeta y sólo esta.</summary>
    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    /// <summary>Fija los valores almacenados tras cargar o guardar y deja los campos en sólo lectura.</summary>
    public virtual void AcceptStoredValues()
    {
        foreach (ValidatedFieldViewModel field in _fields)
        {
            field.AcceptStoredValue();
        }
    }

    /// <summary>Carga los valores guardados; devuelve el motivo si el almacén no responde.</summary>
    public abstract Task<ConfigurationStoreOutcome> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Guarda los valores válidos de la sección; devuelve el motivo si el almacén no responde.</summary>
    public abstract Task<ConfigurationWriteResult> SaveAsync(CancellationToken cancellationToken = default);

    /// <summary>Vuelve a validar todos los campos de la sección y espera el resultado.</summary>
    /// <remarks>
    /// En paralelo: el indicador de cada campo se mantiene visible un tiempo mínimo (§2.9.2 r18), así que
    /// validar uno por uno multiplicaría esa espera por la cantidad de campos.
    /// </remarks>
    public Task RevalidateAllAsync() =>
        Task.WhenAll(_fields.Select(field => field.RevalidateAsync()));

    /// <summary>Limpia los indicadores visuales después de guardar (Anexo E, estado guardado).</summary>
    public void ClearIndicators()
    {
        foreach (ValidatedFieldViewModel field in _fields)
        {
            field.ClearIndicator();
        }
    }

    /// <summary>Agrega un campo a la sección y conecta su aviso de validación.</summary>
    /// <param name="label">Nombre visible del parámetro.</param>
    /// <param name="validate">Regla que decide si el valor es aceptable.</param>
    /// <param name="isEnabled">Falso para los campos que el diseño deshabilita.</param>
    /// <param name="hint">Texto de ayuda opcional.</param>
    /// <param name="isRequired">
    /// Verdadero para los campos obligatorios; falso para los opcionales de S34, que se pintan en amarillo
    /// y no bloquean el inicio del primer proceso.
    /// </param>
    protected ValidatedFieldViewModel AddField(
        string label,
        Func<string?, ValidationResult> validate,
        bool isEnabled = true,
        string? hint = null,
        bool isRequired = true)
    {
        ValidatedFieldViewModel field = new(label, validate, isEnabled, hint, _minimumIndicatorDuration, isRequired);

        field.ValidationCompleted += (_, _) => FieldStateChanged?.Invoke(this, EventArgs.Empty);
        field.PropertyChanged += (_, args) => OnFieldPropertyChanged(args.PropertyName);

        _fields.Add(field);

        return field;
    }

    /// <summary>
    /// Un campo cambió: la tarjeta vuelve a resolver si es obligatoria (A100) y si está completa (A101), y la
    /// pantalla se entera cuando el cambio toca la validación, que es lo que mueve la compuerta de INICIAR.
    /// </summary>
    private void OnFieldPropertyChanged(string? propertyName)
    {
        if (propertyName is nameof(ValidatedFieldViewModel.IsValid)
            or nameof(ValidatedFieldViewModel.IsValidating))
        {
            FieldStateChanged?.Invoke(this, EventArgs.Empty);
        }

        if (propertyName is nameof(ValidatedFieldViewModel.IsValid)
            or nameof(ValidatedFieldViewModel.IsValidating)
            or nameof(ValidatedFieldViewModel.IsFilled)
            or nameof(ValidatedFieldViewModel.IsEnabled)
            or nameof(ValidatedFieldViewModel.Value))
        {
            OnPropertyChanged(nameof(IsComplete));
            OnPropertyChanged(nameof(IsMandatoryCard));
        }
    }

    /// <summary>Texto del campo a partir de un entero guardado; vacío cuando el parámetro está pendiente.</summary>
    protected static string ToText(ConfigurationIntResult result) =>
        result.Succeeded && result.Value is int number
            ? number.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : string.Empty;

    /// <summary>
    /// §2.9.2 r16: un campo vacío es un parámetro pendiente, así que se guarda como nulo y no bloquea; un
    /// valor escrito que no es un entero es inválido y no se persiste. Devuelve falso sólo en ese segundo caso.
    /// </summary>
    protected static bool TryReadPendingNumber(ValidatedFieldViewModel field, out int? value)
    {
        ArgumentNullException.ThrowIfNull(field);

        if (string.IsNullOrWhiteSpace(field.Value))
        {
            value = null;

            return true;
        }

        if (NumericText.TryParseInt(field.Value, out int parsed))
        {
            value = parsed;

            return true;
        }

        value = null;

        return false;
    }

    /// <summary>Texto del campo a partir de texto guardado; vacío cuando el parámetro está pendiente.</summary>
    protected static string ToText(ConfigurationReadResult<string> result) =>
        result.Succeeded ? result.Value ?? string.Empty : string.Empty;
}
