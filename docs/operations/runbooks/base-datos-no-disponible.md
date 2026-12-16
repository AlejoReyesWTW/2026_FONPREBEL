---
title: Runbook — la base de datos local no está disponible
owner: TBD
sources:
  - src/FonPrebel/App.xaml.cs
  - src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs
  - src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs
  - src/FonPrebel/Infrastructure/Database/DatabaseRuntimeSettings.cs
  - src/FonPrebel/Infrastructure/Database/SqlitePragmaInterceptor.cs
  - src/FonPrebel/Infrastructure/Database/AppConfigurationStore.cs
  - src/FonPrebel/Infrastructure/Database/EmailSettingsStore*.cs
  - src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs
  - src/FonPrebel/Infrastructure/Logging/**
  - src/FonPrebel/Presentation/ViewModels/SettingsViewModel*.cs
  - src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs
  - src/FonPrebel/Infrastructure/Email/EmailConnectionProbe.cs
  - src/FonPrebel/Infrastructure/FileStorage/FileServerConnectionProbe.cs
  - tests/FonPrebel.Tests/DatabaseStartupServiceTests.cs
verified: 07804d0
status: current
---

# La base de datos local no está disponible

**Síntomas.**

- **Al arrancar**: diálogo titulado `Base de datos no disponible` con el texto `No se pudo preparar la base de datos local.` + `Detalle: {mensaje}` + `La base existente no se borró ni se recreó. Revisa el archivo errores.log del día antes de volver a abrir la aplicación.`; a continuación la aplicación se cierra con código 1 (`src/FonPrebel/App.xaml.cs:138-146,194-206`). En `errores.log` queda `No se pudieron aplicar las migraciones de la base de datos local. La base existente no se borró ni se recreó.` (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:67-78`).
- **En uso**: en Configuración aparece `No se pudo acceder a la configuración porque la base de datos local no está disponible.` (`src/FonPrebel/Presentation/ViewModels/SettingsViewModel.cs:27-29,257-260,345-355`). En las conexiones puede verse `Sin comprobar: no se pudo leer la configuración ({Outcome}).` o `Sin comprobar: no se pudo leer la configuración de correo ({Outcome}).` (`src/FonPrebel/Infrastructure/FileStorage/FileServerConnectionProbe.cs:86-91`; `src/FonPrebel/Infrastructure/Email/EmailConnectionProbe.cs:87-94`).

**Impacto.** La aplicación no puede persistir configuración, lotes, historial ni correo; si falla al iniciar, no abre la ventana (`src/FonPrebel/App.xaml.cs:140-146`). El código **no borra ni recrea** la base ante un fallo de migración (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:9-10,67-78`); hay una prueba que verifica que el archivo inválido queda intacto y el error va a `errores.log` (`tests/FonPrebel.Tests/DatabaseStartupServiceTests.cs:25-46`).

## Verificar

1. **Leer `errores.log` del día** en `%LOCALAPPDATA%\FonPrebel\Logs\YYYY-MM-DD\errores.log`, desde la pantalla **Logs** si la aplicación abrió, o directamente en disco si no abrió (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:21,39,54,97-104`). Contiene el detalle de la excepción y las líneas de error de la aplicación (`src/FonPrebel/Infrastructure/Logging/FonPrebelLogging.cs:46,77`). El formato de las bitácoras está en [Errores](../errors.md).

2. **Revisar `ejecucion.log` del día** (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:36,101`):
   - Si la base se preparó, debería estar `Base de datos local preparada` (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:60-65`).
   - Si aparece `El parámetro Database.BusyTimeoutMs está pendiente de configurar: se conserva el tiempo de espera por omisión de SQLite.`, es un aviso esperado mientras la clave esté vacía o inválida, no un fallo de arranque (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:104-111`; `src/FonPrebel/Infrastructure/Database/SqlitePragmaInterceptor.cs:15-16,56-59`).
   - En uso, los fallos de almacén registran `No se pudo {leer|guardar|sembrar} el parámetro {Key}: la base local no está accesible o no está migrada. No se modificó nada.` (`src/FonPrebel/Infrastructure/Database/AppConfigurationStore.cs:273-279`), o los mensajes equivalentes de correo: `No se pudo leer el correo activo…`, `No se pudo guardar el correo…`, `No se pudo eliminar el correo…`, `No se pudo contar los correos guardados…` (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.cs:93-100,128-135,152-159`, `src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:118-124`).

3. **Confirmar el archivo de base**: `%LOCALAPPDATA%\FonPrebel\Database\FonPrebel.db` (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:15,18,57-62,80`; `src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs:16,39`). La cadena de conexión activa claves foráneas y pasa por el interceptor que aplica WAL y el tiempo de espera (`src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs:33-55`).

> Inferred: un fallo de permisos de escritura del perfil de Windows o de espacio en disco puede producir el mismo error de migración; revisar acceso y espacio en `%LOCALAPPDATA%\FonPrebel` antes de escalar. El código no hace esa comprobación por su cuenta (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:55-78`).

## Corregir

1. **Si falla al arrancar**: no borrar, renombrar ni recrear `FonPrebel.db`. El mensaje pide revisar `errores.log` del día antes de reabrir (`src/FonPrebel/App.xaml.cs:194-206`); la base existente queda intacta (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:9-10,67-78`; `tests/FonPrebel.Tests/DatabaseStartupServiceTests.cs:25-46`).

2. **Resolver la causa indicada en `errores.log`** (por ejemplo, acceso al archivo/carpeta o archivo corrupto) y volver a abrir la aplicación. Las migraciones se aplican una vez al iniciar (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:53-66`). Si tras corregir la causa el error persiste, escalar.

3. **Si falla en uso**: reintentar la operación desde la pantalla (recargar Configuración o volver a guardar); no hay reintento automático en el código de configuración (`src/FonPrebel/Presentation/ViewModels/SettingsViewModel.cs:174-212,215-291`; `src/FonPrebel/Infrastructure/Database/AppConfigurationStore.cs:171-224`). Si el error vuelve, cerrar y reabrir la aplicación y revisar `errores.log`.

4. **Si el fallo es de lectura de configuración en la comprobación de conexiones**: se muestra el motivo `no se pudo leer la configuración` y la sonda no afirma que el destino responda (`src/FonPrebel/Infrastructure/FileStorage/FileServerConnectionProbe.cs:82-91`; `src/FonPrebel/Infrastructure/Email/EmailConnectionProbe.cs:81-94`). Corregir primero el acceso a la base y volver a comprobar; ver [El correo no conecta o la sesión de Outlook está caducada](correo-no-conecta.md) si el destino es el correo (`src/FonPrebel/Presentation/ViewModels/ConnectionsViewModel.cs:241,266-267`).

5. **Lectura de bitácoras**: si la pantalla **Logs** muestra `No se pudo leer la bitácora del día: {mensaje}`, revisar permisos/acceso al archivo y reintentar con el refresco de la pantalla (`src/FonPrebel/Presentation/ViewModels/LogsViewModel.cs:106-148`).

No hay en el código un procedimiento de respaldo o recuperación de la base SQLite: la política es `TBD (owner: TBD)` (ver [Requisitos no funcionales](../../architecture/nfr.md)).

## Escalar

A quién, por qué canal y con qué tiempo de respuesta: `TBD (owner: TBD)`. Adjuntar: mensaje completo mostrado al analista, líneas de `errores.log` y `ejecucion.log` del día, si el archivo `%LOCALAPPDATA%\FonPrebel\Database\FonPrebel.db` existe y su tamaño, y la versión de la aplicación registrada en `ejecucion.log` (`Aplicación iniciada — versión …`, `src/FonPrebel/App.xaml.cs:133`).

## Open questions

- A quién se escala un fallo de la base local y en qué plazo — `TBD (owner: TBD)`.
- Procedimiento de recuperación o restauración de `FonPrebel.db` y política de respaldo (RPO/RTO) — `TBD (owner: TBD)`; no hay respaldo de SQLite en el código (`tests/FonPrebel.Tests/DatabaseStartupServiceTests.cs:25-46` verifica que no se toca la base al fallar; ver [Requisitos no funcionales](../../architecture/nfr.md)).
- Qué hacer si el archivo de base está corrupto y las migraciones no pueden aplicarse, más allá de conservarlo y revisar `errores.log` — `TBD (owner: TBD)` (`src/FonPrebel/App.xaml.cs:194-206`).
