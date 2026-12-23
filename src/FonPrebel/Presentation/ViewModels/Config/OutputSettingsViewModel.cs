using FonPrebel.Application.Interfaces;
using FonPrebel.Application.Validation;

namespace FonPrebel.Presentation.ViewModels.Config;

/// <summary>
/// Sección «Carpetas de PDFs y Reportes de salida» (S34, S41, S158, S163 y §2.9.1): reúne las <b>rutas de salida</b> de
/// la aplicación —la carpeta raíz donde quedan los PDF de cada jubilado, la de los PDFs descartados, la carpeta
/// opcional de los reportes de notificaciones y la <b>ruta de la bitácora</b> como dato de sólo lectura
/// (S162, spec 0.57 §2.29)—, para que el analista vea de un vistazo las rutas de salida.
/// </summary>
/// <remarks>
/// Usa las claves <c>Output.Folder</c>, <c>Output.ReportsFolder</c> y <c>Output.DiscardedFolder</c>. Las tres son
/// opcionales: la de salida porque el primer proceso corre sin ella —sin ella no se generan PDFs (§2.24.1)—, la
/// de reportes porque las fases 1 a 4 corren sin ella —vacía, se usa la carpeta raíz de salida y dentro se crea
/// la subcarpeta «Reportes» (S164, spec 0.60)—, y la de descartados porque vacía significa <c>Descartados</c>
/// dentro de la carpeta de los PDFs de la raíz y, si tampoco hay carpeta de salida, dentro de la carpeta local de
/// la aplicación. Con un valor escrito se comprueba que la carpeta exista y se pueda escribir, con el mismo aviso
/// que las demás rutas.
/// <para>
/// La carpeta de salida es la <b>raíz</b>: dentro la aplicación crea las subcarpetas <c>PDFs</c>, <c>Respaldo</c>,
/// <c>Reportes</c> y <c>Logs</c>. El campo lleva la ayuda que lo dice, y cuando la ruta configurada termina en
/// <c>\PDFs</c> —la configuración vieja— la tarjeta avisa en ámbar sin bloquear el guardado.
/// </para>
/// <para>
/// La ruta de la bitácora <b>no es un campo configurable</b>: no se valida, no se guarda y no cuenta en el
/// seguimiento de cambios; su valor sale del punto único de la regla (<see cref="ILogPathProvider.LogsDirectory"/>),
/// la misma ruta que la bitácora usa de verdad. El analista puede copiarla pero no escribirla ni cambiarla.
/// </para>
/// </remarks>
public sealed class OutputSettingsViewModel : SettingsSectionViewModel
{
    /// <summary>S158: título visible de la sección, con las dos rutas de salida de la aplicación.</summary>
    public const string SectionTitle = "Carpetas de PDFs y Reportes de salida";

    /// <summary>S164: ayuda del campo de la carpeta donde se guardan los reportes.</summary>
    public const string ReportsFolderHint =
        "Dentro se crea la subcarpeta “Reportes” con el año, el mes y el día. " +
        "Si la dejas vacía, se usa la carpeta raíz de salida. Es opcional.";

    /// <summary>S162: etiqueta del campo de la ruta de la bitácora.</summary>
    public const string LogFolderLabel = "Carpeta de la bitácora (logs)";

    /// <summary>S162: ayuda del campo de la bitácora: la crea la app y se puede copiar para archivarla.</summary>
    public const string LogFolderHint =
        "La crea la aplicación y siempre ahí quedan los logs. Puedes copiarla para archivarla.";

    /// <summary>
    /// S162: aviso cuando la carpeta configurada es una ruta vieja terminada en <c>\PDFs</c>: la carpeta de salida
    /// es la raíz, así que los logs aparecerían dentro de PDFs. Es una recomendación: no bloquea el guardado.
    /// </summary>
    public const string PdfRootWarningText =
        "La ruta configurada termina en «PDFs»: la app va a crear dentro las carpetas PDFs, Respaldo, Reportes " +
        "y Logs, así que apunta a la carpeta que la contiene.";

    /// <summary>S162: ayuda de la carpeta de salida: es la raíz y dentro se crean las cuatro subcarpetas.</summary>
    public const string OutputFolderHint =
        "Esta es la carpeta raíz: dentro la app crea las subcarpetas PDFs, Respaldo, Reportes y Logs. " +
        "Si tienes aquí una ruta terminada en «\\PDFs», cámbiala por la carpeta que la contiene. Es opcional.";

    private readonly IAppConfigurationStore _configurationStore;
    private readonly ILogPathProvider _logPaths;

    public OutputSettingsViewModel(
        IAppConfigurationStore configurationStore,
        ILogPathProvider logPaths,
        TimeSpan? minimumIndicatorDuration = null)
        : base(SectionTitle, minimumIndicatorDuration)
    {
        ArgumentNullException.ThrowIfNull(configurationStore);
        ArgumentNullException.ThrowIfNull(logPaths);

        _configurationStore = configurationStore;
        _logPaths = logPaths;

        Folder = AddField(
            FileRouteValidation.OutputFolderParameter,
            FileRouteValidation.ValidateOutputFolder,
            hint: OutputFolderHint,
            isRequired: false);

        Reports = AddField(
            FileRouteValidation.ReportsFolderParameter,
            FileRouteValidation.ValidateReportsFolder,
            hint: ReportsFolderHint,
            isRequired: false);

        Discarded = AddField(
            FileRouteValidation.DiscardedFolderParameter,
            FileRouteValidation.ValidateDiscardedFolder,
            hint: "Carpeta de los PDFs de una corrida cancelada. Vacía: «Descartados» dentro de la carpeta de los PDFs de la raíz.",
            isRequired: false);

        // S162: el aviso de la carpeta raíz sigue al valor del campo de salida.
        Folder.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ValidatedFieldViewModel.Value))
            {
                OnPropertyChanged(nameof(ShowsPdfRootWarning));
            }
        };
    }

    /// <summary>Carpeta de salida de los PDFs.</summary>
    public ValidatedFieldViewModel Folder { get; }

    /// <summary>Carpeta de los reportes de notificaciones de la fase 5 (S158, S163 y S164, spec 0.60).</summary>
    public ValidatedFieldViewModel Reports { get; }

    /// <summary>Carpeta de los PDFs descartados (§2.28 regla 12 y S163, spec 0.59).</summary>
    public ValidatedFieldViewModel Discarded { get; }

    /// <summary>S162: etiqueta del campo de la ruta de la bitácora.</summary>
    public string LogsFolderLabel => LogFolderLabel;

    /// <summary>S162: ayuda del campo de la ruta de la bitácora.</summary>
    public string LogsFolderHint => LogFolderHint;

    /// <summary>
    /// S162: la ruta donde la aplicación guarda la bitácora, tomada del punto único de la regla
    /// (<see cref="ILogPathProvider.LogsDirectory"/>): la misma que la bitácora usa de verdad. Si no se pudiera
    /// resolver, queda vacía en lugar de romper la pantalla (sin excepciones ni avisos).
    /// </summary>
    public string LogsFolderPath
    {
        get
        {
            try
            {
                return _logPaths.LogsDirectory;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return string.Empty;
            }
        }
    }

    /// <summary>
    /// S162: la tarjeta avisa que la ruta configurada es una configuración vieja terminada en <c>\PDFs</c>. No
    /// bloquea el guardado ni el INICIAR: es una recomendación, no un error.
    /// </summary>
    public bool ShowsPdfRootWarning
    {
        get
        {
            string trimmed = Folder.Value.Trim();

            return trimmed.Equals("PDFs", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.EndsWith("\\PDFs", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Texto del aviso cuando la carpeta configurada termina en «PDFs» (S162).</summary>
    public string PdfRootWarning => PdfRootWarningText;

    public override async Task<ConfigurationStoreOutcome> LoadAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationReadResult<string> read = await _configurationStore
            .ReadTextAsync(AppConfigurationKeys.OutputFolder, cancellationToken)
            .ConfigureAwait(true);

        if (!read.Succeeded)
        {
            return read.Outcome;
        }

        ConfigurationReadResult<string> reports = await _configurationStore
            .ReadTextAsync(AppConfigurationKeys.ReportsFolder, cancellationToken)
            .ConfigureAwait(true);

        if (!reports.Succeeded)
        {
            return reports.Outcome;
        }

        ConfigurationReadResult<string> discarded = await _configurationStore
            .ReadTextAsync(AppConfigurationKeys.DiscardedFolder, cancellationToken)
            .ConfigureAwait(true);

        if (!discarded.Succeeded)
        {
            return discarded.Outcome;
        }

        Folder.Value = read.Value ?? string.Empty;
        Reports.Value = reports.Value ?? string.Empty;
        Discarded.Value = discarded.Value ?? string.Empty;

        return ConfigurationStoreOutcome.Succeeded;
    }

    public override async Task<ConfigurationWriteResult> SaveAsync(CancellationToken cancellationToken = default)
    {
        ConfigurationWriteResult folder = await _configurationStore
            .WriteTextAsync(AppConfigurationKeys.OutputFolder, Folder.Value, cancellationToken)
            .ConfigureAwait(true);

        if (!folder.Succeeded)
        {
            return folder;
        }

        ConfigurationWriteResult reports = await _configurationStore
            .WriteTextAsync(AppConfigurationKeys.ReportsFolder, Reports.Value, cancellationToken)
            .ConfigureAwait(true);

        if (!reports.Succeeded)
        {
            return reports;
        }

        return await _configurationStore
            .WriteTextAsync(AppConfigurationKeys.DiscardedFolder, Discarded.Value, cancellationToken)
            .ConfigureAwait(true);
    }
}
