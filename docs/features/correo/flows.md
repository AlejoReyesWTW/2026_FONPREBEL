---
title: Correo — flujos
owner: TBD
sources:
  - src/FonPrebel/Application/Services/ConnectionMonitor*.cs
  - src/FonPrebel/Application/Services/ConnectionStatePolicy.cs
  - src/FonPrebel/Application/Services/OutlookSessionService.cs
  - src/FonPrebel/Application/Services/OutlookProfileLock.cs
  - src/FonPrebel/Application/Services/EmailSendingService*.cs
  - src/FonPrebel/Infrastructure/Email/EmailConnectionProbe.cs
  - src/FonPrebel/Infrastructure/Outlook/**
  - src/FonPrebel/Infrastructure/Security/EmailCredentialService*.cs
  - src/FonPrebel/Infrastructure/Database/EmailSettingsStore*.cs
  - src/FonPrebel/Presentation/ViewModels/ConnectionsViewModel.cs
  - src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs
  - src/FonPrebel/Presentation/ViewModels/SettingsViewModel.ConnectionOffer.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.*Email*.cs
  - src/FonPrebel/App.xaml.cs
  - tests/FonPrebel.Tests/Connections/**
  - tests/FonPrebel.Tests/Outlook/**
verified: 07804d0
status: current
---

# Flujos

Los cuatro flujos críticos de la capacidad: la comprobación de la conexión del correo (automática y manual), el
ingreso a Outlook web, el envío de la tanda y lo que ocurre cuando la sesión se cae a mitad del envío. El
catálogo de mensajes de error de conexión está en [errores](../../operations/errors.md); los valores de
`Connections.AutoCheckMinutes` y del proxy, en [configuración](../../operations/config.md).

## 1. Comprobación de la conexión del correo (rechequeo automático y manual)

```mermaid
sequenceDiagram
    autonumber
    participant M as ConnectionMonitor
    participant P as EmailConnectionProbe
    participant C as OutlookSessionConnectionCheck
    participant L as OutlookProfileLock
    participant S as OutlookSessionService
    participant D as EmailSettingsStore
    participant E as Edge + Outlook web

    alt Ciclo automático (cada Connections.AutoCheckMinutes)
        M->>M: ResolveIntervalAsync lee la clave (respaldo confirmado: 2 min)
        M->>P: ProbeAsync, si el destino está libre; si está ocupado, lo salta
    else Comprobación manual (Conexiones u oferta tras guardar)
        M->>P: CheckNowAsync espera el turno del destino y llama ProbeAsync
    end
    P->>D: ReadAsync (correo activo)
    alt sin lectura o sin cuenta activa
        P-->>M: Unchecked «no se pudo leer…» o «sin configurar»
    else cuenta activa
        P->>C: CheckAsync(settings)
        C->>L: TryEnter() del perfil de Edge
        alt una tanda de envío tiene el perfil
            C->>C: StoredState lee SessionState guardado, sin abrir Edge
        else perfil libre
            C->>S: EnsureSessionAsync con tope de 2 minutos
            S->>E: abre Edge con el perfil y navega a Outlook web
            alt sesión activa
                S->>D: UpdateSessionStateAsync(ACTIVA, ahora)
                S-->>C: Active
            else dos intentos de ingreso fallidos
                S->>D: UpdateSessionStateAsync(CADUCADA, ahora)
                S-->>C: Failed con intentos
            else falla de Edge o sin contraseña utilizable
                S-->>C: Failed sin intentos / CredentialsUnavailable
            else no termina en el tope
                C-->>C: cancela la espera: Unchecked «comprobación sin terminar»
            end
        end
        C-->>P: Online / Offline / Unchecked con su motivo
    end
    P-->>M: resultado reestampado con clave y nombre «Correo»
    M->>M: ConnectionStatePolicy.Resolve, Record (mini-log máx. 30), Updated
```

- **Ciclo automático.** `ConnectionMonitor` corre como `IHostedService` y arranca con el host
  (`src/FonPrebel/App.xaml.cs:81-90`). Su bucle lee el intervalo vigente en cada ciclo
  (`ConnectionMonitor.RunAsync`, `src/FonPrebel/Application/Services/ConnectionMonitor.cs:209-241`) con
  `ResolveIntervalAsync` (`src/FonPrebel/Application/Services/ConnectionMonitor.Execution.cs:121-141`); el
  respaldo, si la clave no se puede leer, es el valor confirmado de 2 minutos
  (`AppConfigurationKeys.AutoCheckMinutes`, `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:47,88-90`;
  `ConnectionMonitor.ConfirmedAutoCheckInterval`, `ConnectionMonitor.cs:72,268-276`). Un ciclo revisa los
  destinos en orden y nunca deja escapar una excepción (`ConnectionMonitor.cs:242-257`).
- **Un destino a la vez.** El ciclo automático salta el destino si ya se está comprobando
  (`state.Gate.WaitAsync(0)`, `ConnectionMonitor.Execution.cs:22-29`); la comprobación manual espera el turno
  (`CheckNowAsync`, `ConnectionMonitor.cs:178-192`). Prueba:
  `tests/FonPrebel.Tests/Connections/ConnectionMonitorTests.cs:178`.
- **Tope de espera de la validación.** `OutlookSessionConnectionCheck.ValidationWaitLimit` es de 2 minutos
  (`src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:53-58`); el envío, en cambio, conserva
  su espera sin tope (`Specs/especificacion-fon-prebel.md:1795-1801`). Al vencer, la comprobación se cancela y
  devuelve `Unchecked` «comprobación sin terminar» (`OutlookSessionConnectionCheck.cs:116-140`).
- **Camino de respaldo sin abrir Edge.** Si `TryEnter` del perfil devuelve nulo —una tanda de envío lo tiene
  tomado— la comprobación lee el estado guardado (`OutlookSessionConnectionCheck.cs:109-113,186-225`):
  `SessionState` nulo → `Unchecked` «sesión sin comprobar»; `ACTIVA` → `Online` con duración 0; `CADUCADA` →
  `Offline` «sesión de Outlook caducada». Prueba: `tests/FonPrebel.Tests/Connections/OutlookConnectionCheckTests.cs:133`.
- **Reestampado del destino.** `EmailConnectionProbe` reemplaza clave, nombre, hora del intento y duración con
  los de «Correo» (`src/FonPrebel/Infrastructure/Email/EmailConnectionProbe.cs:110-126`); la línea de arranque de
  cada chequeo nombra la cuenta activa y nunca la contraseña (`ConnectionMonitor.Execution.cs:34-48`;
  `tests/FonPrebel.Tests/Connections/EmailCheckLogAccountTests.cs:23`).
- **Decisión y publicación.** `ConnectionStatePolicy.Resolve` no cambia el resultado (no hay umbral de lentitud
  ni estado amarillo, `src/FonPrebel/Application/Services/ConnectionStatePolicy.cs:15-28`); `Record` guarda el
  resultado y lo añade al mini-log acotado a 30 entradas por destino y avisa a la pantalla
  (`ConnectionMonitor.Execution.cs:76-90,144-158`; `ConnectionMonitor.cs:30`). `ConnectionsViewModel` repinta las
  tarjetas en el hilo de interfaz (`src/FonPrebel/Presentation/ViewModels/ConnectionsViewModel.cs:80-113`).
- **Disparadores manuales.** Botón «Comprobar conexión» de la tarjeta Correo
  (`src/FonPrebel/Presentation/Views/ConnectionsView.xaml:144-145`) → `ConnectionsViewModel.CheckAsync`
  (`ConnectionsViewModel.cs:94`); botón «Comprobar ahora» de la oferta que aparece tras guardar Configuración
  (`src/FonPrebel/Presentation/Views/SettingsView.xaml:69`;
  `src/FonPrebel/Presentation/ViewModels/SettingsViewModel.ConnectionOffer.cs:39-74`;
  `SettingsViewModel.cs:282-286`).
- **Parcial: la comprobación del correo puede tardar y no bloquea la interfaz.** Corre en el bucle del monitor;
  la pantalla sólo se actualiza por el evento `Updated` (`ConnectionsViewModel.cs:96-113`).

## 2. Ingreso a la sesión de Outlook (motor de sesión)

```mermaid
sequenceDiagram
    autonumber
    actor A as Analista
    participant S as OutlookSessionService
    participant CR as EmailCredentialService
    participant D as EmailSettingsStore
    participant B as PlaywrightOutlookBrowser
    participant E as Edge + Outlook web

    S->>S: EnsureSessionAsync toma la compuerta (una comprobación a la vez)
    S->>CR: ReadActiveLoginAsync
    CR->>D: lee la fila activa y descifra la contraseña con DPAPI
    alt sin cuenta o sin contraseña utilizable
        S-->>S: NotConfigured o CredentialsUnavailable (no abre Edge, no toca la base)
    else credenciales listas
        S->>B: Create + OpenAsync (perfil persistente, canal msedge)
        S->>B: InspectAsync
        alt SessionActive
            S->>D: UpdateSessionStateAsync(ACTIVA, ahora)
        else TwoFactorRequired
            S-->>A: aviso «Outlook pide verificación en dos pasos…»
            S->>B: WaitForSessionAsync sin tope de tiempo
            A->>E: completa la verificación en Edge o en el celular
        else LoginRequired
            S->>B: SignInAsync(cuenta, contraseña), intento 1 de 2
            Note over B: si la pantalla es «Selección de la cuenta», pulsa «Usar otra cuenta»
            B-->>S: SignedIn / TwoFactorRequired / Rejected
            S->>B: si falla o el doble factor no termina, intento 2 de 2
        end
        alt la sesión quedó activa
            S->>D: UpdateSessionStateAsync(ACTIVA, ahora)
            S-->>S: OutlookSessionResult(Active)
        else dos intentos fallidos
            S->>D: UpdateSessionStateAsync(CADUCADA, ahora)
            S-->>S: OutlookSessionResult(Failed, 2)
        end
    end
```

- **Una comprobación a la vez.** `EnsureSessionAsync` toma un semáforo propio antes de abrir Edge
  (`src/FonPrebel/Application/Services/OutlookSessionService.cs:80-95`); dos comprobaciones simultáneas no abren
  dos navegadores (`tests/FonPrebel.Tests/Outlook/OutlookSessionServiceTests.cs:271`).
- **Credenciales.** `EmailCredentialService.ReadActiveLoginAsync` lee la fila activa (`FindActiveAsync`,
  `src/FonPrebel/Infrastructure/Security/EmailCredentialService.cs:45-99`) y descifra `PasswordCipher` en memoria
  (`:76-88`); si no hay cuenta, no hay secreto o no se descifra en este perfil de Windows, devuelve
  `NotConfigured` o `NotRecoverable`. El detalle de DPAPI está en
  [clasificación de datos](../../security/data-classification.md).
- **Sin credenciales no se abre Edge.** `WithoutCredentials` publica el motivo y devuelve `NotConfigured` o
  `CredentialsUnavailable` sin tocar la base (`OutlookSessionService.cs:142-157`).
- **Edge con perfil propio y visible.** `PlaywrightOutlookBrowser.OpenAsync` lanza el contexto persistente en la
  carpeta `AppPaths.OutlookProfileDirectory` con `Channel = "msedge"`, ventana visible y maximizada
  (`src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:132-153,280-286`;
  `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:93-94`), navega a `OutlookMailUrl` y espera un estado
  reconocible con `WaitForGateAsync` (`PlaywrightOutlookBrowser.cs:292-316`; tope de paso 30 s, `:56-59`).
- **Estados que reconoce la ventana.** `InspectAsync` decide en este orden: doble factor → ingreso (campos de
  cuenta/contraseña o «Selección de la cuenta») → buzón → desconocido
  (`PlaywrightOutlookBrowser.cs:155-181`).
- **Doble factor.** El aviso es exactamente «Outlook pide verificación en dos pasos: complétala en la ventana de
  Edge» (`OutlookSessionService.TwoFactorNotice`, `OutlookSessionService.cs:32-34`); la espera no tiene tope y
  sólo termina con sesión activa, con Outlook volviendo a pedir ingreso (dos lecturas seguidas) o al cancelar
  (`OutlookSessionService.cs:278-298`; `PlaywrightOutlookBrowser.cs:224-252`). La pantalla muestra el aviso
  mientras la fase es `TwoFactorPending` (`ExecutionViewModel.EmailSend.cs:290-310`).
- **Dos intentos de ingreso.** `SignInAsync` repite hasta `MaxSignInAttempts = 2` (`OutlookSessionService.cs:30,193-271`);
  la espera del doble factor no cuenta como intento fallido (`:232-243`); un intento cuenta cuando se completaron
  usuario y contraseña y el ingreso no quedó hecho (`Specs/especificacion-fon-prebel.md:1806-1811`). Tras dos
  intentos fallidos anota `CADUCADA` y devuelve `Failed` (`:266-270`). Pruebas:
  `tests/FonPrebel.Tests/Outlook/OutlookSessionServiceTests.cs:117,147,168`.
- **«Selección de la cuenta».** Antes de ingresar, si la pantalla es la selección de cuenta de Microsoft,
  `TryLeaveAccountChooserAsync` pulsa «Usar otra cuenta» y espera el campo de la cuenta; si no la ofrece o el
  campo no aparece, el intento falla (`src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.Chooser.cs:27-123`;
  `Specs/especificacion-fon-prebel.md:1853-1859`; prueba: `tests/FonPrebel.Tests/Outlook/OutlookAccountChooserTests.cs`).
- **Falla del navegador.** Cualquier excepción de Edge se sanea quitando la contraseña del mensaje, se registra
  sólo el tipo y el texto saneado, y devuelve `Failed` con «No se pudo comprobar la sesión de Outlook en Edge.»
  (`OutlookSessionService.cs:121-138,355-367`; prueba: `tests/FonPrebel.Tests/Outlook/OutlookSessionServiceTests.cs:239`).
- **Cancelar.** La cancelación cierra el navegador, propaga `OperationCanceledException` y no anota nada en la
  base (cancelar no es un intento fallido, `OutlookSessionService.cs:120-124`; prueba:
  `tests/FonPrebel.Tests/Outlook/OutlookSessionServiceTests.cs:189`).
- **Bitácora.** Cada intento y su resultado, el pedido y la finalización del doble factor y el cambio de estado
  quedan en `ejecucion.log`, sin contraseñas ni códigos (`OutlookSessionService.cs:205-212,224-265,278-344`;
  `Specs/especificacion-fon-prebel.md:1849-1852`).

## 3. Envío de una tanda a los destinatarios del lote

```mermaid
sequenceDiagram
    autonumber
    participant V as ExecutionViewModel (fase 4)
    participant S as EmailSendingService
    participant L as OutlookProfileLock
    participant R as BatchRecipientService
    participant SE as OutlookSessionService
    participant B as PlaywrightOutlookBrowser
    participant DB as SQLite

    V->>S: SendBatchAsync en segundo plano, con punto de control de cancelación
    S->>L: EnterAsync: toma el perfil de Edge mientras dure toda la tanda
    S->>DB: lee el correo activo; sin cuenta → NotConfigured (no abre Edge)
    S->>SE: EnsureSessionAsync
    alt sesión no activa
        S-->>V: SessionNotActive (nada enviado)
    else sesión activa
        S->>R: ListAsync(lote)
        S->>DB: ENVIANDO o INCIERTO previos → INCIERTO (CORRIDA_ANTERIOR)
        Note over S: pendientes = PDF GENERADO + correo + SendStatus PENDIENTE
        S->>B: Create + OpenAsync
        loop cada pendiente
            S->>DB: SendStatus = ENVIANDO
            S->>B: SendEmailAsync(Para, Asunto, Cuerpo, PdfPath)
            alt compositor cerrado (Sent)
                S->>DB: SendStatus = ENVIADO + ConfirmedAtUtc
            else fallo conocido o excepción
                S->>DB: SendStatus = FALLIDO (ENVIO_FALLIDO)
            else Outlook vuelve a pedir ingreso
                S->>DB: destinatario vuelve a PENDIENTE
                S->>B: DisposeAsync y EnsureSessionAsync (2 intentos)
                alt recupera
                    S->>B: nuevo navegador y recorre pendientes otra vez
                else no recupera
                    S-->>V: StoppedBySession (enviados confirmados, resto PENDIENTE)
                end
            end
            S->>V: punto de control entre correo y correo
        end
    end
```

- **Precondiciones en pantalla.** El botón «Enviar correos» sólo se habilita con lote cerrado esperando envío,
  fase 3 completada, al menos un destinatario con PDF generado y correo, correo activo configurado y sin corrida
  en curso (`CanSendEmails`, `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.EmailSend.cs:57-65`);
  cumplido eso llama a `SendEmailsAsync` (`ExecutionViewModel.EmailSend.cs:72-76`;
  `ExecutionViewModel.RunEmail.cs:63-170`).
- **Sin correo activo no arranca.** `ExecutionViewModel` muestra la leyenda «Para enviar correos, debe configurar
  un correo» y no abre Edge (`ExecutionViewModel.RunEmail.cs:73-84`;
  `EmailSendText.NotConfiguredLegend`, `src/FonPrebel/Application/Services/EmailSendText.cs:15`). También lo
  valida `EmailSendingService` antes de cualquier efecto (`EmailSendingService.cs:77-91`;
  `Specs/especificacion-fon-prebel.md:1839-1842`; prueba:
  `tests/FonPrebel.Tests/Outlook/EmailSendingServiceTests.cs:144`).
- **El perfil de Edge lo toma la tanda entera.** `SendBatchAsync` entra al perfil con `EnterAsync` y lo suelta al
  terminar (`src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs:16-28`; prueba:
  `tests/FonPrebel.Tests/Outlook/EmailSendProfileLockTests.cs:20`). Mientras tanto, la comprobación de conexión
  usa el camino de respaldo (flujo 1).
- **Sesión antes de enviar.** `EnsureSessionAsync`; si no queda activa no se envía nada y el resultado es
  `SessionNotActive` o `NotConfigured` (`EmailSendingService.cs:94-110`; prueba:
  `tests/FonPrebel.Tests/Outlook/EmailSendingServiceTests.cs:271`).
- **Lista de pendientes.** Sólo cuentan los destinatarios con `PdfStatus == GENERADO`
  (`src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs:128`), que suman a «disponibles»; un
  jubilado sin correo se omite, se registra y no cuenta como enviable (`:132-139`). Sólo los `PENDIENTE` entran
  a la cola (`:143-147`); si no hay ninguno, la tanda termina «No hay correos pendientes por enviar.»
  (`EmailSendingService.cs:139-148`; prueba: `tests/FonPrebel.Tests/Outlook/EmailSendingServiceTests.cs:164,188`).
- **Un correo por jubilado, uno por uno.** Antes de cada envío se persiste `ENVIANDO`
  (`EmailSendingService.cs:221-239`); el mensaje se arma con destinatario, asunto, cuerpo y el PDF de
  `BatchRecipient.PdfPath` (`EmailSendingService.Recipients.cs:31-50`; `EmailSendText.cs:40-55`). Si al
  destinatario le falta `PdfPath`, queda `FALLIDO` con código `SIN_PDF` (`EmailSendingService.cs:197-208`).
- **Éxito.** Sólo se da por enviado cuando el compositor de Outlook se cierra y no reaparece el ingreso
  (`PlaywrightOutlookBrowser.Send.cs:242-263`); se guarda `ENVIADO` con `ConfirmedAtUtc`
  (`EmailSendingService.cs:302-330`), que el almacén exige para aceptar `ENVIADO`
  (`src/FonPrebel/Application/Services/BatchRecipientService.cs:152-159`; prueba:
  `tests/FonPrebel.Tests/Outlook/EmailSendingServiceTests.cs:20`).
- **Un fallo no frena la tanda.** Un `Failed` del navegador o una excepción se convierten en `FALLIDO` con motivo
  seguro `ENVIO_FALLIDO` y la tanda sigue con el siguiente (`EmailSendingService.cs:332-341`;
  `EmailSendingService.Recipients.cs:31-65,209-253`; pruebas:
  `tests/FonPrebel.Tests/Outlook/EmailSendingServiceTests.cs:65,103`;
  `tests/FonPrebel.Tests/Outlook/EmailSendSafetyTests.cs:23,65`). El texto de la excepción y el contenido del
  correo no llegan a la bitácora ni a la base (`EmailSendingService.cs:352-372`).
- **Sin reintentos de un `FALLIDO`.** No hay reintento automático ni botón de reenvío; el destinatario `FALLIDO`
  queda fuera de la cola (`EmailSendingService.Recipients.cs:145`; ver [estados](states.md)).
- **Cancelación y corte entre correos.** El punto de control se consulta entre correo y correo, nunca a mitad de
  un envío (`EmailSendingService.cs:344-347,352-355`; `EmailSendingService.Recipients.cs:263-291`;
  `ExecutionViewModel.RunEmail.cs:265-284`); si pide parar, el resultado es `Cancelled` con lo ya procesado y el
  resto pendiente. Prueba: `tests/FonPrebel.Tests/Outlook/EmailSendingServiceTests.cs:310`. La parada del
  analista además cancela la espera de sesión o de doble factor (`ExecutionViewModel.RunEmail.cs:121-144`).
- **Aviso a la pantalla.** Cada cambio persistido dispara `RecipientStatusChanged`
  (`EmailSendingService.Recipients.cs:255-261`); la pantalla relee los destinatarios de la base, no de una copia
  local (`ExecutionViewModel.EmailSend.cs:179-198,245-281`).
- **Resultado en la fase.** `Completed` cierra la fase y el lote (`ExecutionViewModel.RunEmail.cs:220-239`);
  `StoppedBySession` la marca fallida con «SESION_CADUCADA» y el lote queda reanudable
  (`ExecutionViewModel.RunEmail.cs:204-218`; `EmailPhaseNotices.cs:27-29`); un error inesperado la marca fallida
  con texto seguro (`ExecutionViewModel.RunEmail.cs:148-165`).

## 4. Cuando se cae la conexión a mitad de la tanda

```mermaid
sequenceDiagram
    autonumber
    participant B as PlaywrightOutlookBrowser
    participant S as EmailSendingService
    participant SE as OutlookSessionService
    participant DB as SQLite
    participant V as ExecutionViewModel
    participant M as ConnectionMonitor

    B->>S: OutlookSendResult.SessionExpired (Outlook volvió a pedir ingreso)
    S->>DB: el destinatario en curso vuelve a PENDIENTE
    S->>B: DisposeAsync: cierra el navegador que tiene el perfil
    S->>SE: EnsureSessionAsync
    alt recupera en dos intentos
        SE->>DB: SessionState = ACTIVA
        S->>DB: relee pendientes
        S->>S: continúa desde el primer pendiente
    else no recupera
        SE->>DB: SessionState = CADUCADA (sólo si hubo dos intentos)
        S-->>V: StoppedBySession(sent, pending)
        V->>V: fase 4 fallida con SESION_CADUCADA; lote reanudable
    end
    Note over M: el ciclo automático sigue: si la tanda tiene el perfil,<br/>la sonda lee el estado guardado; si no, abre Edge y valida
    M->>DB: CADUCADA guardada → Offline «sesión de Outlook caducada»
```

- **Cómo se detecta.** Cualquier paso del envío que revele la pantalla de ingreso devuelve
  `OutlookSendOutcome.SessionExpired` (`src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.Send.cs:119-122,186-189,251-253`).
- **Qué hace el servicio.** Devuelve al destinatario en curso a `PENDIENTE`
  (`EmailSendingService.cs:252-255`; `EmailSendingService.Recipients.cs:179-207`), cierra el navegador que tiene
  abierto el perfil antes de pedir la sesión otra vez (`EmailSendingService.cs:257-259`;
  `tests/FonPrebel.Tests/Outlook/EmailSendSafetyTests.cs:91`) y llama a `EnsureSessionAsync`
  (`EmailSendingService.cs:261-262`).
- **Si recupera.** Abre un navegador nuevo y relee los pendientes de la base, continuando desde el primero
  (`EmailSendingService.cs:289-300`; prueba: `tests/FonPrebel.Tests/Outlook/EmailSendingServiceTests.cs:231`). No
  hay tope de recuperaciones por tanda: se repite el ciclo cada vez que Outlook vuelva a vencer la sesión (ver
  [estados](states.md)).
- **Si no recupera.** Registra la parada con enviados y pendientes, y devuelve `StoppedBySession`
  (`EmailSendingService.cs:265-287`; `Specs/especificacion-fon-prebel.md:1831-1836`); lo enviado queda `ENVIADO`
  y el resto `PENDIENTE`, de modo que el lote es reanudable. Prueba:
  `tests/FonPrebel.Tests/Outlook/EmailSendingServiceTests.cs:271`. La pantalla muestra «Envío detenido por sesión
  vencida: N enviado(s) y M pendiente(s). El lote queda reanudable.» y registra la fase fallida con
  `SESION_CADUCADA` (`src/FonPrebel/Presentation/ViewModels/Execution/EmailPhaseNotices.cs:27-29`;
  `ExecutionViewModel.RunEmail.cs:204-218`).
- **Mientras la tanda corre.** La comprobación de conexión no abre un segundo Edge: si la tanda tiene el perfil,
  lee el estado guardado (`src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:109-113,186-225`;
  prueba: `tests/FonPrebel.Tests/Connections/OutlookConnectionCheckTests.cs:133`).
- **Si el fallo no fue de sesión.** Una contraseña que ya no se descifra o un fallo de Edge en la comprobación
  dejan el estado guardado como estaba (ver hallazgos en [estados](states.md)).

## Ver también

[README](README.md) · [Datos](data.md) · [Estados](states.md) · [Configuración](../../operations/config.md) ·
[Errores](../../operations/errors.md) · [Clasificación de datos](../../security/data-classification.md) ·
[Arquitectura — contenedores](../../architecture/c4-containers.md) · [Lotes — flujos](../lotes/flows.md)
