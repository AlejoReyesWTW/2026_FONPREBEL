namespace FonPrebel.Application.Interfaces;

/// <summary>
/// Claves registradas en la tabla <c>AppConfiguration</c> (§3.6 del diseño de datos). Son las únicas
/// que admiten lectura y escritura: un parámetro nuevo exige registrarlo acá para que no se inventen
/// claves desde la interfaz (S6).
/// </summary>
/// <remarks>
/// Sólo dos claves tienen un valor confirmado por el spec: el intervalo de verificación automática de
/// 2 minutos y el modo WAL activado (§2.9.1 y §3.6). El resto arranca con <c>Value</c> nulo, que
/// significa "pendiente de configurar", y la pantalla lo muestra vacío.
/// <para>
/// S31, S32, S35 y S36 (versiones 0.15 y 0.16) retiraron las cuatro claves <c>FileServer.Route1..Route4</c>,
/// el umbral de conexión lenta y los dos contadores de trabajadores: el servidor de archivos quedó
/// descartado y los dos insumos viven en sus propias claves de <c>Inputs.*</c>.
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
    /// Carpeta local de salida de informes (§2.6 y §2.9.1): es el campo opcional de la tarjeta «Salida»,
    /// el que se marca en amarillo porque no es requisito para el primer proceso. Sin valor, la fase 5
    /// usa la carpeta <c>Salida/</c> de los datos locales (§2.6).
    /// </summary>
    public const string OutputFolder = "Output.Folder";

    /// <summary>
    /// Carpeta de PDFs descartados (§2.28 regla 12): el campo de texto que vive junto a la carpeta de salida. Vacía
    /// significa <c>Descartados</c> dentro de la carpeta de salida y, si tampoco hay carpeta de salida, dentro de
    /// la carpeta local de la aplicación. Nunca se dejan los descartados mezclados con los válidos.
    /// </summary>
    public const string DiscardedFolder = "Output.DiscardedFolder";

    /// <summary>
    /// Tenant ID del registro de aplicación de Entra ID con el que la aplicación accede a SharePoint
    /// (§2.10.3 y Anexo G, versión 0.15). Sin valor por defecto: lo entrega TI.
    /// </summary>
    public const string SharePointTenantId = "SharePoint.TenantId";

    /// <summary>
    /// Client ID del mismo registro de aplicación (§2.10.3 y Anexo G). Sin valor por defecto: lo entrega TI.
    /// </summary>
    public const string SharePointClientId = "SharePoint.ClientId";

    /// <summary>Intervalo de verificación automática en minutos; único valor confirmado: 2 (§2.9.1).</summary>
    public const string AutoCheckMinutes = "Connections.AutoCheckMinutes";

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

    /// <summary>Las claves registradas, en el orden en que se siembran.</summary>
    public static IReadOnlyList<string> Registered { get; } = new[]
    {
        ConsolidadoPath,
        PlanillaPath,
        ConsolidatedSheet,
        PlanillaSheet,
        OutputFolder,
        DiscardedFolder,
        SharePointTenantId,
        SharePointClientId,
        AutoCheckMinutes,
        ProxyEnabled,
        ProxyText,
        SendTimeoutSeconds,
        BusyTimeoutMs,
        WalEnabled,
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
        WalEnabled => "true",
        _ => null,
    };
}
