using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FonPrebel.Application.Interfaces;
using FonPrebel.Presentation.ViewModels.Config;
using Microsoft.Extensions.Logging;

namespace FonPrebel.Presentation.ViewModels;

/// <summary>
/// Seguimiento de cambios, rechazo con nombres y confirmación modal de la pantalla Configuración
/// (§2.9.2 r10-r13 y r17): el botón Guardar se habilita sólo con un cambio real respecto de lo almacenado,
/// un valor escrito que no pasa su comprobación se rechaza nombrando el campo, y un guardado que deja la
/// configuración incompleta para operar pide confirmación antes de escribir.
/// </summary>
public sealed partial class SettingsViewModel
{
    /// <summary>Título del aviso modal de §2.9.2 r12.</summary>
    public const string IncompleteSaveTitle = "Configuración incompleta";

    /// <summary>
    /// Texto del aviso modal de §2.9.2 r12: la información se guarda, pero sin todos los campos
    /// obligatorios el aplicativo no va a poder ejecutarse correctamente.
    /// </summary>
    public const string IncompleteSaveMessage =
        "La información se va a guardar, pero todavía falta completar campos obligatorios. " +
        "Sin todos los campos obligatorios completos, el aplicativo no va a poder ejecutarse correctamente. " +
        "¿Deseas guardar de todos modos?";

    /// <summary>Estado informado cuando el analista cancela el aviso: no se escribió nada.</summary>
    public const string SaveCancelledMessage =
        "No se guardó la configuración: los cambios quedan en pantalla.";

    /// <summary>S46: título del aviso informativo que sigue a un guardado exitoso.</summary>
    public const string SavedAcknowledgeTitle = "Configuración guardada";

    /// <summary>S46: primera parte del aviso, igual para todos los guardados exitosos.</summary>
    public const string SavedAcknowledgeHeader =
        "La información quedó guardada y ya puedes empezar con la fase 1 desde Ejecución: leer la BASE y completar la PLANILLA DE COBROS.";

    /// <summary>Grupo opcional «carpeta de PDFs de salida», tal como se nombra en el aviso de S46.</summary>
    private const string PdfFolderGroup = "la carpeta de los PDFs de salida";

    /// <summary>Grupo opcional «datos del correo», tal como se nombra en el aviso de S46.</summary>
    private const string EmailGroup = "los datos del correo";

    /// <summary>
    /// S46: texto del aviso informativo posterior a un guardado exitoso. La segunda parte nombra sólo los
    /// datos opcionales que faltan, cada uno con lo que deja de hacer el proceso; si no falta ninguno, lo dice
    /// en positivo. Nunca impide guardar: un dato opcional no es requisito para el primer proceso (S34/S42).
    /// </summary>
    public string SavedAcknowledgeMessage
    {
        get
        {
            bool missingPdfFolder = !Output.Folder.IsFilled;
            bool missingEmail = !HasEmailData();

            if (!missingPdfFolder && !missingEmail)
            {
                return SavedAcknowledgeHeader +
                       "\n\nLa carpeta de los PDFs de salida y los datos del correo ya están completos: " +
                       "los PDFs se van a generar y los correos se van a enviar.";
            }

            List<string> missing = [];
            if (missingPdfFolder)
            {
                missing.Add(PdfFolderGroup);
            }

            if (missingEmail)
            {
                missing.Add(EmailGroup);
            }

            string groups = string.Join(" y ", missing);
            string consequence = (missingPdfFolder, missingEmail) switch
            {
                (true, true) => "no se generan los PDFs y no se envían los correos",
                (true, false) => "no se generan los PDFs",
                _ => "no se envían los correos",
            };

            string verb = missing.Count == 1 ? "Todavía falta" : "Todavía faltan";

            return $"{SavedAcknowledgeHeader}\n\n{verb} {groups}. Sin eso el proceso corre igual, pero {consequence}.";
        }
    }

    /// <summary>S46: un guardado exitoso siempre deja su aviso informativo, sin bloquear la escritura.</summary>
    private void AnnounceSavedConfiguration() =>
        _confirmationDialog.Acknowledge(SavedAcknowledgeTitle, SavedAcknowledgeMessage);

    /// <summary>Título del modal de eliminación del correo (§2.9.3 r3).</summary>
    public const string DeleteEmailTitle = "Eliminar correo";

    /// <summary>Pregunta del modal: dice exactamente qué hace eliminar y qué no (§2.9.3 r3 y §2.29).</summary>
    public const string DeleteEmailMessage =
        "El correo quedará inactivo en la base y los campos de correo y contraseña quedarán vacíos. " +
        "La fila no se borra: queda como antecedente. ¿Deseas eliminar el correo?";

    /// <summary>Etiqueta del botón que confirma la eliminación (§2.29: los botones dicen qué hacen).</summary>
    public const string DeleteEmailConfirmLabel = "Sí, eliminar el correo";

    /// <summary>Etiqueta del botón que rechaza la eliminación.</summary>
    public const string DeleteEmailDeclineLabel = "No, dejarlo";

    /// <summary>Estado informado cuando el correo quedó inactivo y los campos vacíos.</summary>
    public const string EmailDeletedMessage =
        "Correo eliminado: quedó inactivo en la base y los campos de correo y contraseña están vacíos.";

    /// <summary>
    /// §2.9.3 r3: eliminar el correo pregunta antes en un modal y sólo si el analista confirma marca la fila
    /// inactiva en la base, limpia el secreto cifrado y vacía los campos. Cerrar el modal sin confirmar no
    /// cambia nada.
    /// </summary>
    [RelayCommand]
    public async Task DeleteEmailAsync(CancellationToken cancellationToken = default)
    {
        bool confirmed = _confirmationDialog.Confirm(
            DeleteEmailTitle,
            DeleteEmailMessage,
            DeleteEmailConfirmLabel,
            DeleteEmailDeclineLabel);

        if (!confirmed)
        {
            return;
        }

        IsBusy = true;

        try
        {
            ConfigurationWriteResult result = await Email
                .DeleteAsync(cancellationToken)
                .ConfigureAwait(true);

            if (!result.Succeeded)
            {
                HasStorageError = true;
                SetStatus(StorageErrorMessage, isError: true);
                PublishReadiness();

                return;
            }

            HasStorageError = false;
            SetStatus(EmailDeletedMessage, isError: false);
            Email.ClearIndicators();
            _logger.LogInformation("Correo eliminado por el analista: quedó inactivo en la base local");
            NotifySaveStateChanged();
            PublishReadiness();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Los datos del correo están completos cuando hay con qué enviar: una cuenta activa y su contraseña
    /// guardada o recién escrita (§2.9.3). Sin eso el proceso corre igual, pero no se envían correos.
    /// </summary>
    private bool HasEmailData() =>
        Email.Account.IsFilled && (Email.Password.IsFilled || Email.Credentials.HasStoredPassword);

    /// <summary>§2.9.2 r10: verdadero sólo si algún valor difiere del almacenado, incluida la hoja elegida.</summary>
    public bool HasChanges =>
        AllFields.Any(field => field.HasValueChanged) || Proxy.HasProxyChanged || Fill.HasSelectionChanges;

    /// <summary>§2.9.2 r10: el botón Guardar sólo se habilita con un cambio real.</summary>
    public bool CanSave => HasChanges && !IsBusy;

    /// <summary>
    /// A99: se puede descartar lo editado mientras haya un cambio real y la pantalla no esté trabajando. Es la
    /// misma condición que habilita Guardar, así los dos botones cuentan la misma historia (§2.9.2 r10).
    /// </summary>
    public bool CanCancel => HasChanges && !IsBusy;

    /// <summary>A99: estado informado cuando el analista descarta lo editado.</summary>
    public const string CancelledMessage =
        "Se descartaron los cambios. La configuración quedó como estaba guardada.";

    /// <summary>
    /// S18, S34 y §2.9.2 r12: la configuración alcanza para operar sólo con todos los campos obligatorios
    /// válidos y completados. Es el mismo estado que gobierna el botón INICIAR. Un obligatorio vacío ya es
    /// inválido para su propia regla, así que el inicio queda cerrado aunque el guardado parcial sí se
    /// permita (§2.9.2 r16); un campo opcional vacío no cierra el inicio, porque el primer proceso —leer la
    /// BASE y completar la PLANILLA— corre sin él. A42 dejó las credenciales fuera del gate: INICIAR no las
    /// exige. S42 (A50) dejó a SharePoint, el correo, el proxy y la carpeta de PDFs como opcionales: los únicos
    /// obligatorios son las dos rutas de los libros, y el texto del proxy sólo mientras su interruptor está
    /// encendido (§2.9.2 r7).
    /// </summary>
    private bool IsConfigurationCompleteForOperation =>
        !HasStorageError
        && RequiredFields.All(field => field.IsValid && !field.IsValidating);

    /// <summary>
    /// A100 y A101: campos que muestra la tarjeta «Correo», que son los suyos más los del proxy, porque desde
    /// S37 el proxy vive adentro de esa tarjeta y no es tarjeta propia.
    /// </summary>
    private IReadOnlyList<ValidatedFieldViewModel> EmailCardFields =>
        Email.Fields.Concat(Proxy.Fields).ToArray();

    /// <summary>A100: la tarjeta «Correo» es obligatoria cuando el texto del proxy, que vive adentro, lo es.</summary>
    public bool IsEmailCardMandatory => SettingsSectionViewModel.IsCardMandatory(EmailCardFields);

    /// <summary>A101: la tarjeta «Correo» está completa cuando lo están sus campos y también los del proxy.</summary>
    public bool IsEmailCardComplete => SettingsSectionViewModel.IsCardComplete(EmailCardFields);

    /// <summary>
    /// A99: descarta <em>todo</em> lo editado en todas las tarjetas y vuelve a lo que está guardado.
    /// </summary>
    /// <remarks>
    /// Vuelve a leer la configuración de la base en vez de guardar una copia paralela que se pueda desviar
    /// (r3), y no pide confirmación porque no destruye nada guardado (r2). Al volver, Guardar queda inactivo
    /// porque no hay nada pendiente y las marcas de validación de lo que se estaba editando quedan limpias (r4).
    /// </remarks>
    public async Task CancelAsync(CancellationToken cancellationToken = default)
    {
        if (!HasChanges)
        {
            return;
        }

        await LoadAsync(cancellationToken).ConfigureAwait(true);

        foreach (SettingsSectionViewModel section in Sections)
        {
            section.ClearIndicators();
        }

        if (HasStorageError)
        {
            return;
        }

        SetStatus(CancelledMessage, isError: false);
        _logger.LogInformation("Configuración descartada: la pantalla volvió a los valores guardados");
    }

    /// <summary>Descarta lo editado desde la pantalla (A99); sólo se puede pulsar con algo pendiente.</summary>
    [RelayCommand(CanExecute = nameof(CanCancel))]
    private Task Cancel() => CancelAsync();

    /// <summary>
    /// §2.9.2 r17: mensaje que nombra cada campo con un valor escrito que impide guardar, con el motivo de
    /// su comprobación. Reemplaza el "revisa los campos marcados" genérico: el analista nunca adivina.
    /// </summary>
    /// <param name="blockers">Campos que bloquean el guardado, en el orden en que se muestran.</param>
    public static string DescribeBlockers(IEnumerable<ValidatedFieldViewModel> blockers)
    {
        ArgumentNullException.ThrowIfNull(blockers);

        string[] lines = blockers.Select(field => $"{field.Label}: {field.Motive}").ToArray();

        return $"{SaveBlockedHeader} Estos campos lo impiden: {string.Join(" ", lines)}";
    }

    /// <summary>§2.9.2 r12: aviso modal previo a persistir una configuración incompleta para operar.</summary>
    private bool ConfirmIncompleteSave() => _confirmationDialog.Confirm(IncompleteSaveTitle, IncompleteSaveMessage);

    /// <summary>
    /// Fija la referencia de comparación: los valores recién cargados o recién guardados. Deja además los
    /// campos en sólo lectura (§2.9.2 r14).
    /// </summary>
    private void AcceptStoredValues()
    {
        foreach (SettingsSectionViewModel section in Sections)
        {
            section.AcceptStoredValues();
        }

        NotifySaveStateChanged();
    }

    private void NotifySaveStateChanged()
    {
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanCancel));
        SaveCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// A100 y A101: la tarjeta «Correo» junta sus campos con los del proxy, así que sus dos estados se vuelven a
    /// resolver cuando cambia cualquiera de los dos grupos.
    /// </summary>
    private void NotifyCardStateChanged()
    {
        OnPropertyChanged(nameof(IsEmailCardMandatory));
        OnPropertyChanged(nameof(IsEmailCardComplete));
    }

    private void OnFieldValueChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ValidatedFieldViewModel.Value)
            or nameof(ValidatedFieldViewModel.HasValueChanged))
        {
            NotifySaveStateChanged();
        }

        if (e.PropertyName is nameof(ValidatedFieldViewModel.IsValid)
            or nameof(ValidatedFieldViewModel.IsValidating)
            or nameof(ValidatedFieldViewModel.IsFilled)
            or nameof(ValidatedFieldViewModel.IsEnabled)
            or nameof(ValidatedFieldViewModel.Value))
        {
            NotifyCardStateChanged();
        }
    }

    private void OnProxyPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProxySettingsViewModel.IsProxyEnabled)
            or nameof(ProxySettingsViewModel.HasProxyChanged))
        {
            NotifySaveStateChanged();
        }

        NotifyCardStateChanged();
    }
}
