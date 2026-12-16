---
title: Runbook — el correo no conecta o la sesión de Outlook está caducada
owner: TBD
sources:
  - src/FonPrebel/Application/Services/OutlookSessionService.cs
  - src/FonPrebel/Application/Services/ConnectionMonitor.cs
  - src/FonPrebel/Application/Services/ConnectionMonitor.Execution.cs
  - src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs
  - src/FonPrebel/Infrastructure/Email/EmailConnectionProbe.cs
  - src/FonPrebel/Infrastructure/Security/**
  - src/FonPrebel/Infrastructure/Database/EmailSettingsStore*.cs
  - src/FonPrebel/Presentation/ViewModels/ConnectionsViewModel.cs
  - src/FonPrebel/Presentation/ViewModels/SettingsViewModel*.cs
  - src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/EmailPhaseNotices.cs
  - src/FonPrebel/Infrastructure/Logging/**
  - src/FonPrebel/App.xaml.cs
  - src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs
verified: 07804d0
status: current
---

# El correo no conecta o la sesión de Outlook está caducada

**Síntomas.** En la pantalla **Conexiones**, la tarjeta **Correo** muestra `Sin comprobar` o `No responde` con uno de los motivos de la tabla de más abajo (`src/FonPrebel/Presentation/ViewModels/ConnectionsViewModel.cs:140-155`; `src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:36-58`). En la fase 4 el envío se detiene con `Envío detenido por sesión vencida: {sent} enviado(s) y {pending} pendiente(s). El lote queda reanudable.` (`src/FonPrebel/Presentation/ViewModels/Execution/EmailPhaseNotices.cs:28-29`). En `ejecucion.log` aparecen líneas como `Ingreso a Outlook: dos intentos fallidos; la sesión queda Caducada y el envío de correos se detiene.` (`src/FonPrebel/Application/Services/OutlookSessionService.cs:266-269`).

**Impacto.** La aplicación no envía correos: la sesión de Outlook no queda activa o no hay credencial utilizable (`src/FonPrebel/Application/Services/OutlookSessionService.cs:142-156,264-270`). El lote queda reanudable para el siguiente intento (`src/FonPrebel/Presentation/ViewModels/Execution/EmailPhaseNotices.cs:28-29`). El resto de las fases no depende de la sesión de Outlook para configurarse; la tarjeta de correo es opcional en Configuración (`src/FonPrebel/Presentation/ViewModels/SettingsViewModel.Changes.cs:190-199`).

## Verificar

1. **Pantalla Conexiones → tarjeta Correo.** Allí están el punto de estado, el motivo y el mini-log de los últimos intentos (`src/FonPrebel/Presentation/ViewModels/ConnectionsViewModel.cs:186-195,280-295`). El botón **Comprobar conexión** ejecuta una comprobación manual (`src/FonPrebel/Presentation/ViewModels/ConnectionsViewModel.cs:241,266-267`; `src/FonPrebel/Application/Services/ConnectionMonitor.cs:178-191`).

2. **Pantalla Logs → día en curso → `ejecucion.log`.** El formato de línea y los nombres de archivo están descritos en [Errores](../errors.md). Buscar por la cuenta o por estas frases:

   | Frase en `ejecucion.log` | Significado | Fuente |
   |---|---|---|
   | `Comprobando conexión con Correo de la cuenta {cuenta}` | Inicio de una comprobación de correo | `src/FonPrebel/Application/Services/ConnectionMonitor.Execution.cs:36-48` |
   | `Conexión con Correo: {Estado}. {Mensaje}` | Resultado de la comprobación con estado y mensaje | `src/FonPrebel/Application/Services/ConnectionMonitor.Execution.cs:78-84` |
   | `Ingreso a Outlook: intento {n} de 2` | Intento de ingreso con la cuenta y contraseña guardadas | `src/FonPrebel/Application/Services/OutlookSessionService.cs:201-212` |
   | `Ingreso a Outlook: intento {n} de 2 fallido — Outlook no aceptó las credenciales…` | El intento no dejó sesión activa | `src/FonPrebel/Application/Services/OutlookSessionService.cs:244-259` |
   | `dos intentos fallidos; la sesión queda Caducada…` | Se agotaron los dos intentos; el envío se detiene | `src/FonPrebel/Application/Services/OutlookSessionService.cs:264-269` |
   | `Outlook pide verificación en dos pasos: complétala en la ventana de Edge` | Espera de doble factor; no tiene tope de tiempo | `src/FonPrebel/Application/Services/OutlookSessionService.cs:32-34,274-286` |
   | `Sesión de Outlook: {Activa|Caducada}, comprobada a las {hora}` | Estado anotado en la base y en la bitácora | `src/FonPrebel/Application/Services/OutlookSessionService.cs:315-342` |
   | `No se pudo comprobar la sesión de Outlook en Edge ({Tipo}): {Motivo}` | Falla de Edge/Outlook antes de intentar ingreso; el motivo se sanea sin contraseña | `src/FonPrebel/Application/Services/OutlookSessionService.cs:127-137` |

   Revisar también `errores.log` si aparece una excepción no controlada de la sonda (`src/FonPrebel/Application/Services/ConnectionMonitor.Execution.cs:56-70`).

3. **Interpretar el motivo visible** (`Reason` de la sonda):

   | Motivo / estado | Causa según el código | Qué hacer | Fuente |
   |---|---|---|---|
   | `sin configurar` (`Sin comprobar`) | No hay correo activo guardado en `EmailConfiguration`; no se abre Edge | Cargar correo y contraseña en Configuración y guardar | `src/FonPrebel/Infrastructure/Email/EmailConnectionProbe.cs:99-106`; `src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:181-184` |
   | `no se pudo leer la configuración de correo` (`Sin comprobar`) | No se pudo leer `EmailConfiguration` de la base local | Revisar [La base de datos local no está disponible](base-datos-no-disponible.md) y `errores.log` | `src/FonPrebel/Infrastructure/Email/EmailConnectionProbe.cs:87-96,111-118`; `src/FonPrebel/Infrastructure/Database/EmailSettingsStore.cs:93-100` |
   | `sin contraseña utilizable` (`Sin comprobar`) | El correo activo no tiene contraseña guardada o DPAPI no puede descifrarla en este perfil de Windows | Volver a escribir la contraseña en Configuración y guardar; luego comprobar conexión | `src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:48,168-173`; `src/FonPrebel/Application/Services/OutlookSessionService.cs:41-42,150-156`; `src/FonPrebel/Infrastructure/Database/EmailSettingsStore.cs:71-84`; `src/FonPrebel/Infrastructure/Security/DpapiCredentialProvider.cs:55-76` |
   | `sesión de Outlook caducada` (`No responde`) | Dos intentos de ingreso fallidos dejaron `CADUCADA`, o el estado guardado en la base es `CADUCADA` | Pulsar **Comprobar conexión** y completar el ingreso (y la verificación en dos pasos, si aparece) en la ventana de Edge | `src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:39,154-160,219-225`; `src/FonPrebel/Application/Services/OutlookSessionService.cs:264-270` |
   | `no se pudo comprobar la sesión en Edge` (`No responde`) | Edge u Outlook no se pudieron usar; no hubo intentos de ingreso | Reintentar **Comprobar conexión**; si persiste, revisar el equipo/Edge y escalar | `src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:45,161-167`; `src/FonPrebel/Application/Services/OutlookSessionService.cs:45-49,122-137` |
   | `comprobación sin terminar` (`Sin comprobar`) | La validación superó el tope de 2 minutos y se canceló (`ValidationWaitLimit`) | Pulsar **Comprobar conexión** y completar la verificación en Edge; la espera del envío no tiene ese tope | `src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:51-58,118-139` |
   | `sesión sin comprobar` (`Sin comprobar`) | Una tanda de envío tiene tomado el perfil de Edge; la comprobación lee el estado guardado y todavía no hay estado | Se comprueba al enviar correos o al terminar la tanda | `src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:106-113,190-206` |
   | `Responde` | La sesión quedó activa tras una comprobación real o el estado guardado es `ACTIVA` | No requiere acción | `src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:146-153,208-214` |

4. **Verificar la configuración del correo.** En Configuración, tarjeta **Correo y credenciales**, confirmar que hay una cuenta activa y contraseña guardada; la contraseña se muestra enmascarada y nunca se registra en bitácoras (`src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs:13-17,45-56`; `src/FonPrebel/Infrastructure/Logging/FonPrebelLogging.cs:15-18`). El perfil de Edge que conserva la sesión vive en `%LOCALAPPDATA%\FonPrebel\Edge\Outlook` (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:30-33,88-94`; `src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:11,25`).

## Corregir

1. **Sin correo configurado**: cargar el correo y la contraseña en la tarjeta **Correo y credenciales** y guardar. Los pasos y reglas de la tarjeta están en [Configuración](../config.md); una cuenta vacía deja el correo inactivo y sin secreto (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:48-51,128-145`).

2. **Contraseña no utilizable** (no hay contraseña o no se descifra en este perfil de Windows): volver a escribir la contraseña en Configuración y guardar. Al guardar una contraseña nueva se limpia el estado de sesión guardado para que se vuelva a comprobar (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:68-89`). DPAPI usa el ámbito `CurrentUser`: un contenido cifrado en otro perfil de Windows no se descifra aquí (`src/FonPrebel/Infrastructure/Security/DpapiCredentialProvider.cs:8-13,55-76`).

3. **Sesión caducada, doble factor o falla de Edge**: en **Conexiones**, pulsar **Comprobar conexión** en la tarjeta **Correo**. La aplicación abre Edge con su perfil propio (`%LOCALAPPDATA%\FonPrebel\Edge\Outlook`) y completa usuario y contraseña; como máximo hace dos intentos de ingreso (`src/FonPrebel/Application/Services/OutlookSessionService.cs:29-30,192-270`; `src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:11,25`). Si Outlook pide verificación en dos pasos, completarla en la ventana de Edge: el aviso es `Outlook pide verificación en dos pasos: complétala en la ventana de Edge` y la espera no tiene tope de tiempo en el envío (`src/FonPrebel/Application/Services/OutlookSessionService.cs:32-34,274-286`). Si la sesión queda activa, la bitácora registra `Sesión de Outlook: Activa, comprobada a las {hora}.` (`src/FonPrebel/Application/Services/OutlookSessionService.cs:315-342`).

4. **Tanda de envío detenida por sesión vencida**: una vez que la tarjeta **Correo** muestre `Responde`, reanudar el lote desde Ejecución. El paso de reanudación valida las huellas de los insumos y está descrito en [Lote atascado en ejecución](lote-interrumpido.md); el flujo de correo está en [correo — flujos](../../features/correo/flows.md). Los correos ya enviados quedan como enviados y el resto pendiente (`src/FonPrebel/Presentation/ViewModels/Execution/EmailPhaseNotices.cs:28-29`).

5. **Comprobación de correo durante una tanda**: si el perfil de Edge está tomado por el envío, no abrir otra ventana de Edge a mano sobre el mismo perfil; la comprobación muestra el estado guardado en la base hasta que termine la tanda (`src/FonPrebel/Application/Services/OutlookSessionService.cs:81-84`; `src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:106-113,190-225`).

No se encontró en el código una política de reintento automático distinta de: el rechequeo de conexiones corre en segundo plano cada `Connections.AutoCheckMinutes` y el botón **Comprobar conexión** permite reintentar a mano (`src/FonPrebel/Application/Services/ConnectionMonitor.cs:209-233`; `src/FonPrebel/Presentation/ViewModels/ConnectionsViewModel.cs:241,266-267`).

## Escalar

A quién, por qué canal y con qué tiempo de respuesta: `TBD (owner: TBD)`. Adjuntar: hora y fecha del incidente, código de lote si lo hay, cuenta de correo activa (nunca la contraseña), estado y motivo mostrados en **Conexiones**, y las líneas correspondientes de `ejecucion.log` y `errores.log` del día (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:36-54,97-108`; `src/FonPrebel/Infrastructure/Logging/FonPrebelLogging.cs:45-47,65-78`).

## Open questions

- A quién se escala un fallo de Edge/Outlook y en qué plazo — `TBD (owner: TBD)`.
- Procedimiento si el perfil `Edge\Outlook` queda corrupto o hay que reiniciarlo — `TBD (owner: TBD)`; el código sólo declara que el perfil es persistente y no se borra al cerrar la aplicación (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:88-94`).
- Si la verificación en dos pasos debe documentarse con un tiempo máximo operativo; el envío espera sin tope y la comprobación corta a los 2 minutos (`src/FonPrebel/Application/Services/OutlookSessionService.cs:274-286`; `src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:51-58`).
