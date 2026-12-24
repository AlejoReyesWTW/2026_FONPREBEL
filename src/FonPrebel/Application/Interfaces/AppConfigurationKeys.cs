namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Claves registradas en la tabla <c>AppConfiguration</c> (§3.6 del diseño de datos). Son las únicas
/// que admiten lectura y escritura: un parámetro nuevo exige registrarlo acá para que no se inventen
/// claves desde la interfaz (S6).
/// </summary>
/// <remarks>
/// Sólo tres claves tienen un valor confirmado por el spec: el intervalo de verificación automática de
/// 2 minutos, el interruptor de la verificación automática encendido (S172, versión 0.66) y el modo WAL
/// activado (§2.9.1 y §3.6). El resto arranca con <c>Value</c> nulo, que
/// significa "pendiente de configurar", y la pantalla lo muestra vacío.
/// <para>
/// S31, S32, S35 y S36 (versiones 0.15 y 0.16) retiraron las cuatro claves <c>FileServer.Route1..Route4</c>,
/// el umbral de conexión lenta y los dos contadores de trabajadores: el servidor de archivos quedó
/// descartado y los dos insumos viven en sus propias claves de <c>Inputs.*</c>. S68 (versión 0.32) retiró
/// <c>SharePoint.TenantId</c> y <c>SharePoint.ClientId</c>: la 1.0.0 trabaja con rutas locales.
/// </para>
/// </remarks>
public static class AppConfigurationKeys
{
    /// <summary>Ruta del Consolidado 1: el archivo que se lee y no se modifica (§1.1, versión 0.16).</summary>
    public const string ConsolidadoPath = "Inputs.ConsolidadoPath";

    /// <summary>Ruta del Consolidado 2: la planilla que se llena y se sobrescribe (§1.1, versión 0.16).</summary>
    public const string PlanillaPath = "Inputs.PlanillaPath";

    /// <summary>Hoja del Consolidado 1 que se lee (Anexo H.3).</summary>
    public const string ConsolidatedSheet = "Inputs.ConsolidadoSheet";
    /// <summary>Hoja del Consolidado 2 que se llena (Anexo H.3).</summary>
    public const string PlanillaSheet = "Inputs.PlanillaSheet";

    /// <summary>
    /// Carpeta local de salida de los PDFs (§2.6, §2.9.1 y S158): es el campo opcional de la sección «Carpetas de
    /// PDFs y Reportes de salida», el que se marca en amarillo porque no es requisito para el primer proceso. Sin
    /// valor no se generan PDFs (§2.24.1) y el respaldo de la PLANILLA va bajo la salida local de la aplicación.
    /// </summary>
    public const string OutputFolder = "Output.Folder";

    /// <summary>
    /// S158 (spec 0.56, §2.9.1 y §2.12.2): carpeta que el analista indica para los informes de la fase 5. Vive en
    /// la sección «Carpetas de PDFs y Reportes de salida», junto a la carpeta de los PDFs, y se valida como las
    /// demás rutas. Vacía significa que el informe de notificaciones no se genera y la app lo dice; no tiene valor
    /// por defecto (§2.9.1).
    /// </summary>
    public const string ReportsFolder = "Output.ReportsFolder";

    /// <summary>
    /// Carpeta de PDFs descartados (§2.28 regla 12): el campo de texto que vive junto a la carpeta de salida. Vacía
    /// significa <c>Descartados</c> dentro de la carpeta de salida y, si tampoco hay carpeta de salida, dentro de
    /// la carpeta local de la aplicación. Nunca se dejan los descartados mezclados con los válidos.
    /// </summary>
    public const string DiscardedFolder = "Output.DiscardedFolder";

    /// <summary>Intervalo de verificación automática en minutos; único valor confirmado: 2 (§2.9.1).</summary>
    public const string AutoCheckMinutes = "Connections.AutoCheckMinutes";

    /// <summary>
    /// S172 (spec 0.66): interruptor «Verificar la conexión automáticamente» de la tarjeta «Intervalos y
    /// concurrencia». El spec lo confirma encendido: apagado, la comprobación automática no ocurre y quedan
    /// la manual —el botón «Comprobar conexión»— y la del envío.
    /// </summary>
    public const string AutoCheckEnabled = "Connections.AutoCheckEnabled";

    /// <summary>Interruptor de proxy (§2.9.1).</summary>
    public const string ProxyEnabled = "Mail.ProxyEnabled";

    /// <summary>Texto del proxy; obligatorio sólo si el interruptor está encendido (§2.9.2 r7).</summary>
    public const string ProxyText = "Mail.ProxyText";

    /// <summary>Tiempo máximo de espera por envío, en segundos; pendiente (§2.9.1).</summary>
    public const string SendTimeoutSeconds = "Mail.SendTimeoutSeconds";

    /// <summary>Tiempo de espera ante bloqueo de SQLite, en milisegundos; pendiente (§5.4).</summary>
    public const string BusyTimeoutMs = "Database.BusyTimeoutMs";

    /// <summary>Modo WAL; el spec ordena activarlo, así que el valor confirmado es <c>true</c> (§3.6).</summary>
    public const string WalEnabled = "Database.WalEnabled";

    /// <summary>
    /// S166 (spec 0.61): la cuenta con la que la aplicación inició sesión la última vez en su perfil propio de
    /// Edge. La escribe la aplicación al terminar un ingreso con éxito y la lee la comprobación de la sesión;
    /// en blanco (nula) significa que todavía no se ingresó con ninguna cuenta. No es un parámetro de la
    /// pantalla de Configuración: no tiene valor por defecto inventado y no se muestra en ningún formulario.
    /// </summary>
    public const string SessionAccount = "Outlook.SessionAccount";

    /// <summary>
    /// S169 (spec 0.63): marca de que el perfil propio de Edge de la aplicación ya quedó inicializado.
    /// La escribe la aplicación cuando una comprobación de sesión termina bien, y en «true» sólo cuando
    /// el primer arranque quedó en pie; mientras siga vacía, un arranque headless que muere al instante
    /// puede tener su único reintento visible de primer arranque. No es un parámetro de la pantalla de
    /// Configuración: no tiene valor por defecto inventado y no se muestra en ningún formulario.
    /// </summary>
    public const string ProfileInitialized = "Outlook.ProfileInitialized";

    /// <summary>Las claves registradas, en el orden en que se siembran.</summary>
    public static IReadOnlyList<string> Registered { get; } = new[]
    {
        ConsolidadoPath,
        PlanillaPath,
        ConsolidatedSheet,
        PlanillaSheet,
        OutputFolder,
        ReportsFolder,
        DiscardedFolder,
        AutoCheckMinutes,
        AutoCheckEnabled,
        ProxyEnabled,
        ProxyText,
        SendTimeoutSeconds,
        BusyTimeoutMs,
        WalEnabled,
        SessionAccount,
        ProfileInitialized,
    };

    /// <summary>Indica si la clave está registrada en el diseño de datos.</summary>
    public static bool IsRegistered(string key) => Registered.Contains(key, StringComparer.Ordinal);

    /// <summary>
    /// Valor inicial confirmado de una clave, o nulo cuando el spec no lo fija. "Ningún parámetro tiene
    /// un valor por defecto inventado" (§2.9.1).
    /// </summary>
    public static string? ConfirmedInitialValue(string key) => key switch
    {
        AutoCheckMinutes => "2",
        AutoCheckEnabled => "true",
        WalEnabled => "true",
        _ => null,
    };
}
