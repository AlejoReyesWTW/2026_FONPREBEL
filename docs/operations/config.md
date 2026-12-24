---
title: Configuración
owner: TBD
sources:
  - src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs
  - src/FonPrebel/Application/Interfaces/IAppConfigurationStore.cs
  - src/FonPrebel/Application/Interfaces/IEmailSettingsStore.cs
  - src/FonPrebel/Application/Interfaces/ConfigurationStoreResults.cs
  - src/FonPrebel/Application/Validation/**
  - src/FonPrebel/Domain/Entities/AppConfiguration.cs
  - src/FonPrebel/Domain/Entities/EmailConfiguration.cs
  - src/FonPrebel/Infrastructure/Database/AppConfigurationStore.cs
  - src/FonPrebel/Infrastructure/Database/EmailSettingsStore*.cs
  - src/FonPrebel/Infrastructure/Database/DatabaseRuntimeSettings.cs
  - src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs
  - src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs
  - src/FonPrebel/Infrastructure/Database/SqlitePragmaInterceptor.cs
  - src/FonPrebel/Infrastructure/Database/Configurations/EmailConfigurationEntityConfiguration.cs
  - src/FonPrebel/Infrastructure/Database/AppDbContext.cs
  - src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs
  - src/FonPrebel/Infrastructure/Security/**
  - src/FonPrebel/Presentation/ViewModels/SettingsViewModel*.cs
  - src/FonPrebel/Presentation/ViewModels/Config/**
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs
  - src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs
  - src/FonPrebel/Application/Services/ConnectionMonitor.Execution.cs
  - src/FonPrebel/Application/Services/OutlookSessionService.cs
  - src/FonPrebel/Presentation/Navigation/SectionCatalog.cs
verified: 0bee3b2
status: current
---

# Configuración

No hay archivos `appsettings*.json` ni parámetros de la aplicación leídos de variables de entorno en el repositorio: la configuración editable vive en la base SQLite local, en la tabla clave/valor `AppConfiguration` y en la tabla `EmailConfiguration` (`src/FonPrebel/Infrastructure/Database/AppDbContext.cs:26-28`; `src/FonPrebel/App.xaml.cs:53-61`; `src/FonPrebel/Infrastructure/Database/ConfigurationServiceCollectionExtensions.cs:22-23`). El proyecto no incluye paquetes de configuración externos (`src/FonPrebel/FonPrebel.csproj:15-32`).

## Tabla `AppConfiguration` (clave / valor)

`AppConfiguration` tiene `Key` como clave primaria, `Value` de texto, `UpdatedAtUtc` y `UpdatedBy` (`src/FonPrebel/Domain/Entities/AppConfiguration.cs:13-23`). Un `Value` nulo significa «pendiente de configurar» y la pantalla lo muestra vacío (`src/FonPrebel/Domain/Entities/AppConfiguration.cs:7-10`). Sólo se siembran los tres valores que el código da por confirmados (`src/FonPrebel/Infrastructure/Database/AppConfigurationStore.cs:174-232`; `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:97-116,121-131`); el resto queda en `NULL`.

| Clave | Valor inicial | Efecto | Quién lo cambia | Validación / lectura | Fuente |
|---|---|---|---|---|---|
| `Inputs.ConsolidadoPath` | `NULL` | Ruta del Consolidado 1 (la BASE); el archivo sólo se lee | Analista, tarjeta «Lectura de la BASE y completado de la PLANILLA DE COBROS» | `ValidateConsolidadoInput`: obligatoria, archivo existente; no exige permiso de escritura | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:21-22`; `src/FonPrebel/Application/Validation/FileRouteValidation.cs:40-41,108-123`; `src/FonPrebel/Presentation/ViewModels/Config/FillSettingsViewModel.cs:151` |
| `Inputs.PlanillaPath` | `NULL` | Ruta del Consolidado 2 (la PLANILLA); la fase 2 lo sobrescribe | Analista, misma tarjeta | `ValidatePlanillaInput`: obligatoria, archivo existente y abrible para escritura (3 intentos de 150 ms ante `IOException` transitoria) | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:24-25`; `src/FonPrebel/Application/Validation/FileRouteValidation.cs:23-26,45-59,145-171`; `src/FonPrebel/Presentation/ViewModels/Config/FillSettingsViewModel.cs:160` |
| `Inputs.ConsolidadoSheet` | `NULL` | Hoja del Consolidado 1 que se lee | Analista; se elige de la lista de hojas visibles cuando la ruta quedó válida | La lista sale de leer el libro (`ListSheets`); la hoja guardada se restaura sólo si sigue existiendo. No hay validador estático de hoja en `Application/Validation` | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:28`; `src/FonPrebel/Presentation/ViewModels/Config/FillSettingsViewModel.Sheets.cs:14-42,104-137` |
| `Inputs.PlanillaSheet` | `NULL` | Hoja del Consolidado 2 que se llena | Analista, mismo desplegable | Igual que la hoja del Consolidado 1 | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:30`; `src/FonPrebel/Presentation/ViewModels/Config/FillSettingsViewModel.Sheets.cs:50-78,104-137` |
| `Output.Folder` | `NULL` | Carpeta local de salida de informes. Si está vacía, la fase 3 se omite; el comentario de la clave indica que sin valor la fase 5 usa `Salida/` de los datos locales | Analista, tarjeta «Carpeta de PDFs de salida» | Opcional; si tiene valor, `ValidateOutputFolder`: carpeta existente y sonda de escritura | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:30-37`; `src/FonPrebel/Application/Validation/FileRouteValidation.cs:65-82`; `src/FonPrebel/Presentation/ViewModels/Config/OutputSettingsViewModel.cs:27-31,75`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:74-86` |
| `Output.DiscardedFolder` | `NULL` | Carpeta de PDFs descartados. Vacía significa `Descartados` dentro de la carpeta de salida y, sin carpeta de salida, dentro de la carpeta local de la aplicación | Analista, misma tarjeta | Opcional; si tiene valor, `ValidateDiscardedFolder`: carpeta existente y sonda de escritura | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:39-44`; `src/FonPrebel/Application/Validation/FileRouteValidation.cs:88-104`; `src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs:14-20`; `src/FonPrebel/Presentation/ViewModels/Config/OutputSettingsViewModel.cs:33-37,84` |
| `Connections.AutoCheckMinutes` | `"2"` | Intervalo en minutos del rechequeo automático de conexiones; se vuelve a leer en cada ciclo y, si no se puede leer, se usa el valor confirmado de 2 minutos | Analista, tarjeta «Intervalos y concurrencia» | Entero positivo en minutos (`1` a `int.MaxValue`) | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:46-47,88-90`; `src/FonPrebel/Application/Services/ConnectionMonitor.Execution.cs:121-141`; `src/FonPrebel/Application/Validation/ConcurrencySettingsValidation.cs:14-20`; `src/FonPrebel/Presentation/ViewModels/Config/IntervalsSettingsViewModel.cs:26-31` |
| `Connections.AutoCheckEnabled` | `"true"` | Interruptor «Verificar la conexión automáticamente» de la verificación automática de conexiones: encendido, el ciclo automático comprueba cada `Connections.AutoCheckMinutes`; apagado, no hay ciclo automático y quedan la comprobación manual («Comprobar conexión») y la del envío | Analista, tarjeta «Intervalos y concurrencia», interruptor «Verificar la conexión automáticamente» | Booleano; vacío es válido (pendiente de configurar) y el campo sólo acepta «true»/«false»; sin valor guardado —o sin poder leer la clave— el monitor lo lee como encendido, y con la clave en falso salta el ciclo automático y lo anota en la bitácora | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:58-63,97-116,121-131`; `src/FonPrebel/Application/Services/ConnectionMonitor.Execution.cs:18-29,136-146`; `src/FonPrebel/Presentation/ViewModels/Config/IntervalsSettingsViewModel.cs:46-51,58-64,80-91,113-115,118-124`; `src/FonPrebel/Presentation/Views/SettingsView.xaml:303-306` |
| `Mail.ProxyEnabled` | `NULL` | Interruptor del proxy; nulo se interpreta como apagado en la pantalla | Analista, al final de la tarjeta «Correo y credenciales» | Booleano; apagado guarda `Mail.ProxyText` en nulo | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:49-50`; `src/FonPrebel/Presentation/ViewModels/Config/ProxySettingsViewModel.cs:79,88-99` |
| `Mail.ProxyText` | `NULL` | Texto del proxy; sólo obligatorio con el interruptor encendido | Analista, misma tarjeta | `ValidateText`: obligatorio sólo si el proxy está activado | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:52-53`; `src/FonPrebel/Application/Validation/ProxySettingsValidation.cs:21-31`; `src/FonPrebel/Presentation/ViewModels/Config/ProxySettingsViewModel.cs:32-41,96-99` |
| `Mail.SendTimeoutSeconds` | `NULL` | Según el comentario de la clave: tiempo máximo de espera por envío, en segundos; pendiente | `TBD (owner: TBD)` | No se encontró campo en pantalla ni consumidor en `src/FonPrebel` | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:55-56` |
| `Database.BusyTimeoutMs` | `NULL` | Tiempo de espera ante bloqueo de SQLite, en milisegundos. Si es un entero `>= 0` se aplica `PRAGMA busy_timeout`; si no, no se envía y se registra un aviso | `TBD (owner: TBD)` (sin campo en pantalla) | Se lee al iniciar, después de migrar; entero `>= 0` | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:58-59`; `src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:97-111`; `src/FonPrebel/Infrastructure/Database/SqlitePragmaInterceptor.cs:56-59` |
| `Database.WalEnabled` | `"true"` | Activa `PRAGMA journal_mode = WAL` en las conexiones | `TBD (owner: TBD)` (sin campo en pantalla) | Se lee al iniciar, después de migrar; booleano | `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:61-62,91`; `src/FonPrebel/Infrastructure/Database/DatabaseRuntimeSettings.cs:14-17`; `src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:91-95`; `src/FonPrebel/Infrastructure/Database/SqlitePragmaInterceptor.cs:51-54` |

Notas de lectura:

- Las conexiones que se abren durante `Database.Migrate()` usan los valores por omisión de `DatabaseRuntimeSettings`; a partir de la lectura de `AppConfiguration` el interceptor aplica lo configurado (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:13-15,58-61`).
- Si `Database.BusyTimeoutMs` está vacío o inválido, la aplicación registra el aviso `El parámetro Database.BusyTimeoutMs está pendiente de configurar: se conserva el tiempo de espera por omisión de SQLite.` (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:104-111`).
- `AppConfiguration.UpdatedBy` existe en la entidad, pero el almacén sólo escribe `Value` y `UpdatedAtUtc` (`src/FonPrebel/Domain/Entities/AppConfiguration.cs:22-23`; `src/FonPrebel/Infrastructure/Database/AppConfigurationStore.cs:228-268`).

> Inferred: `Mail.ProxyEnabled` y `Mail.ProxyText` sólo aparecen en las claves, los validadores y la pantalla Configuración; no se encontró otro consumidor en `src/FonPrebel` (`src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:50,53`; `src/FonPrebel/Presentation/ViewModels/Config/ProxySettingsViewModel.cs:32-117`).

## Reglas de validación de configuración

`ValidationResult.Invalid` construye el mensaje con el nombre visible del parámetro y el detalle: `"{Parámetro}: {detalle}"` (`src/FonPrebel/Application/Validation/ValidationResult.cs:17-23`). El catálogo de mensajes exactos está en [Errores](errors.md).

| Validador | Regla | Archivo |
|---|---|---|
| `FileRouteValidation.ValidateConsolidadoInput` | `Ruta de la BASE` obligatoria; debe existir como archivo (si es carpeta lo dice); no comprueba escritura | `src/FonPrebel/Application/Validation/FileRouteValidation.cs:40-41,108-124` |
| `FileRouteValidation.ValidatePlanillaInput` | `Ruta de la PLANILLA` obligatoria y existente como archivo; además se abre para lectura/escritura (3 intentos con 150 ms de espera ante `IOException` transitoria) | `src/FonPrebel/Application/Validation/FileRouteValidation.cs:23-26,45-59,145-171` |
| `FileRouteValidation.ValidateOutputFolder` / `ValidateDiscardedFolder` | Vacías son válidas; con valor deben ser una carpeta existente y se crea y borra un archivo sonda `.fonprebel-{guid}.tmp` para comprobar escritura | `src/FonPrebel/Application/Validation/FileRouteValidation.cs:65-104,126-142,172-203` |
| `EmailSettingsValidation.ValidateAccount` | Vacío es válido; con valor debe ser una dirección de correo válida | `src/FonPrebel/Application/Validation/EmailSettingsValidation.cs:20-36` |
| `EmailSettingsValidation.ValidatePassword` | Vacía es válida y no se impone ninguna regla de formato | `src/FonPrebel/Application/Validation/EmailSettingsValidation.cs:38-39` |
| `ProxySettingsValidation.ValidateText` | Con el proxy apagado el texto no se valida; encendido es obligatorio | `src/FonPrebel/Application/Validation/ProxySettingsValidation.cs:21-31` |
| `ConcurrencySettingsValidation.ValidateAutoCheckMinutes` | Entero positivo en minutos; usa `NumericText.ValidateInteger` con mínimo 1 | `src/FonPrebel/Application/Validation/ConcurrencySettingsValidation.cs:14-20`; `src/FonPrebel/Application/Validation/NumericText.cs:24-41` |
| `CredentialValidation` | Contraseña anterior, nueva y confirmación obligatorias; la confirmación debe coincidir con la nueva | `src/FonPrebel/Application/Validation/CredentialValidation.cs:19-47` |
| `ExcelColumnMap` | No valida configuración: resuelve encabezados de Excel ignorando mayúsculas, tildes y espacios repetidos | `src/FonPrebel/Application/Validation/ExcelColumnMap.cs:8-29,77-112,117-123` |

Comportamiento al guardar (`src/FonPrebel/Presentation/ViewModels/SettingsViewModel.cs:215-291`):

- El botón Guardar sólo se habilita si hay un cambio real respecto de lo guardado (`src/FonPrebel/Presentation/ViewModels/SettingsViewModel.Changes.cs:171-175`).
- Un valor escrito que no pasa su validación rechaza el guardado y el mensaje nombra cada campo con su motivo (`src/FonPrebel/Presentation/ViewModels/SettingsViewModel.cs:226-242`; `src/FonPrebel/Presentation/ViewModels/SettingsViewModel.Changes.cs:271-279`).
- Un guardado válido que deja campos obligatorios vacíos se persiste sólo tras confirmar el modal «Configuración incompleta» (`src/FonPrebel/Presentation/ViewModels/SettingsViewModel.cs:245-254`; `src/FonPrebel/Presentation/ViewModels/SettingsViewModel.Changes.cs:19-33,263`).
- El botón INICIAR se habilita cuando todos los campos obligatorios activos son válidos y la pantalla no está ocupada (`src/FonPrebel/Presentation/ViewModels/SettingsViewModel.cs:170-172,336-343`; `src/FonPrebel/Presentation/ViewModels/SettingsViewModel.Changes.cs:196-199`; `src/FonPrebel/Application/Services/ConfigurationReadinessGate.cs:9-27`).

> Inferred: `CredentialValidation` no tiene consumidores en el código de producción; sólo lo referencian las pruebas (`tests/FonPrebel.Tests/Configuration/ConfigurationValidationTests.cs:158-168`). La tarjeta actual de correo usa directamente `EmailSettingsValidation` (`src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs:45-56`).

## Tarjeta «Correo y credenciales» (`EmailConfiguration`)

La tabla `EmailConfiguration` guarda una fila por cada correo configurado y una sola fila activa a la vez; la unicidad del correo activo la garantiza el índice único filtrado `IX_EmailConfiguration_IsActive` con filtro `"IsActive" = 1` (`src/FonPrebel/Domain/Entities/EmailConfiguration.cs:5-15`; `src/FonPrebel/Infrastructure/Database/Configurations/EmailConfigurationEntityConfiguration.cs:20-24,46-49`). El cifrado con DPAPI y el manejo de la credencial están en [Autenticación y credenciales](../security/auth.md); el detalle de la entidad y su ciclo está en [correo — datos](../features/correo/data.md) y [correo — flujos](../features/correo/flows.md).

| Campo | Regla y efecto | Fuente |
|---|---|---|
| `Account` | Texto; vacío permitido (sin correo activo). Si tiene valor, debe ser una dirección de correo válida. Se guarda recortado | `src/FonPrebel/Application/Validation/EmailSettingsValidation.cs:20-36`; `src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs:98-102`; `src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:34,159-160` |
| `PasswordCipher` | **Desde la versión 0.73 el campo de contraseña no se muestra en Configuración, no se exige y no se valida** (el ingreso a Outlook es manual en la ventana de Edge); la clave almacenada se conserva. Antes: contraseña cifrada con DPAPI `CurrentUser` y una entropía fija de la aplicación; es el único dato cifrado de la base | `src/FonPrebel/Domain/Entities/EmailConfiguration.cs:30-31`; `src/FonPrebel/Infrastructure/Security/DpapiCredentialProvider.cs:8-25,27-76`; `src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs:13-17,104-112` |
| `PasswordUpdatedAtUtc` | Momento del último cambio del secreto, en UTC | `src/FonPrebel/Domain/Entities/EmailConfiguration.cs:33-34` |
| `IsActive` | Verdadero sólo en el correo activo; el índice filtrado admite uno solo | `src/FonPrebel/Domain/Entities/EmailConfiguration.cs:36-37`; `src/FonPrebel/Infrastructure/Database/Configurations/EmailConfigurationEntityConfiguration.cs:39-49` |
| `SessionState` / `SessionCheckedAtUtc` | Estado de la sesión de Outlook (`ACTIVA` o `CADUCADA`) y momento en que se comprobó, en UTC; lo anota el motor de sesión al comprobar | `src/FonPrebel/Domain/Entities/EmailConfiguration.cs:39-43`; `src/FonPrebel/Infrastructure/Database/EmailSettingsStore.cs:162-193`; `src/FonPrebel/Application/Services/OutlookSessionService.cs:315-337` |
| `UpdatedAtUtc` | Momento de la última actualización del registro, en UTC | `src/FonPrebel/Domain/Entities/EmailConfiguration.cs:45-46` |

Comportamiento de guardado y borrado:

- Cuenta nueva o distinta de la activa: la fila activa anterior queda inactiva, sin secreto, y se inserta una fila nueva; ambas escrituras van en una transacción (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:91-114`).
- La misma cuenta: se actualiza su fila; una contraseña vacía conserva la guardada; si se escribe contraseña nueva se actualiza el cifrado y se limpia el estado de sesión guardado para que se vuelva a comprobar (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:68-89`).
- Cuenta vacía: la fila activa queda inactiva y sin secreto (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:48-51,128-145`).
- Eliminar el correo: la fila no se borra; queda inactiva, con su cuenta y sin secreto, y la pantalla queda vacía (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.cs:103-136`; `src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs:137-151`).
- El proxy (`Mail.ProxyEnabled` y `Mail.ProxyText`) vive al final de esta tarjeta, no en una tarjeta propia (`src/FonPrebel/Presentation/ViewModels/Config/ProxySettingsViewModel.cs:9-12`; `src/FonPrebel/Presentation/ViewModels/SettingsViewModel.cs:135-154`).

## Rutas fijas (no configurables)

Estas rutas se resuelven desde `%LOCALAPPDATA%` y no tienen campo en Configuración; el detalle de cuándo aparece cada una está en [Ejecución local](local-setup.md) y la tabla completa de datos en [Despliegue](../architecture/deployment.md).

| Ruta | Constante / resolución | Fuente |
|---|---|---|
| `%LOCALAPPDATA%\FonPrebel` | `AppPaths.ApplicationFolderName` | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:15,57-62` |
| `%LOCALAPPDATA%\FonPrebel\Database\FonPrebel.db` | `DatabaseFolderName` + `DatabaseSetup.DatabaseFileName` | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:18,80`; `src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs:16,39` |
| `%LOCALAPPDATA%\FonPrebel\Logs\YYYY-MM-DD\` | `LogsFolderName`, `DayFolderFormat`, `ejecucion.log`, `errores.log`, `inconsistencias.log`; nombres anteriores `execution.log` y `errors.log` | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:21,36-54,97-116` |
| `%LOCALAPPDATA%\FonPrebel\Salida\` | `SalidaFolderName` | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:24,86` |
| `%LOCALAPPDATA%\FonPrebel\Edge\Outlook\` | `EdgeFolderName` + `OutlookProfileFolderName` | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:30-33,88-94` |

## Feature flags

No se encontró ningún mecanismo de feature flags en el código (ni paquete, ni tabla, ni archivo de banderas; `src/FonPrebel/FonPrebel.csproj:15-32`; `src/FonPrebel/Infrastructure/Database/AppDbContext.cs:18-30`). El único interruptor de configuración es el del proxy (`Mail.ProxyEnabled`, ya descrito); además, la sección `login` está deshabilitada en el catálogo de navegación, lo que corresponde a un módulo reservado y no a un feature flag (`src/FonPrebel/Presentation/Navigation/SectionCatalog.cs:21`; `src/FonPrebel/Presentation/ViewModels/LoginViewModel.cs:4-10`).

## Open questions

- Valores reales de las rutas de la BASE, la PLANILLA y sus hojas, carpeta de salida, carpeta de descartados, correo y proxy — `TBD (owner: TBD)` (los carga el analista o los entrega TI).
- Quién configura y con qué valor `Mail.SendTimeoutSeconds` — `TBD (owner: TBD)`; la clave está registrada pero no se encontró campo en pantalla ni consumidor (`src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:55-56`).
- Quién configura `Database.BusyTimeoutMs` y `Database.WalEnabled`, y con qué valores — `TBD (owner: TBD)`; no hay campo en pantalla (`src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:58-62`).
- Efecto real del proxy (`Mail.ProxyEnabled` / `Mail.ProxyText`) fuera de la pantalla Configuración — `TBD (owner: TBD)`; no se encontró consumidor en `src/FonPrebel` (ver [Requisitos no funcionales](../architecture/nfr.md)).
- Formato y reglas de validación del texto del proxy — `TBD (owner: TBD)` (`src/FonPrebel/Application/Validation/ProxySettingsValidation.cs:21-31`).
- Si `CredentialValidation` es código que se conservará para una interfaz futura o quedó sin uso — `TBD (owner: TBD)` (`src/FonPrebel/Application/Validation/CredentialValidation.cs:19-47`).
- Si `AppConfiguration.UpdatedBy` debe registrar el usuario que cambió un parámetro — `TBD (owner: TBD)`; hoy la entidad tiene la columna y el almacén no la escribe (`src/FonPrebel/Domain/Entities/AppConfiguration.cs:22-23`; `src/FonPrebel/Infrastructure/Database/AppConfigurationStore.cs:228-268`).
