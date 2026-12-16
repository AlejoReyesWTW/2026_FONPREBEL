---
title: Correo — estados
owner: TBD
sources:
  - src/FonPrebel/Domain/Enums/EmailSessionState.cs
  - src/FonPrebel/Domain/Enums/SendStatus.cs
  - src/FonPrebel/Application/Services/OutlookSessionService.cs
  - src/FonPrebel/Application/Services/EmailSendingService*.cs
  - src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs
  - src/FonPrebel/Application/Services/BatchRecipientService.cs
  - src/FonPrebel/Infrastructure/Database/EmailSettingsStore*.cs
  - src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs
  - src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs
  - src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.Send.cs
  - tests/FonPrebel.Tests/Outlook/**
  - tests/FonPrebel.Tests/Configuration/EmailSettingsStoreTests.cs
verified: 07804d0
status: current
---

# Estados

Dos enumeraciones con estado observable:

- `EmailSessionState`, guardado en `EmailConfiguration.SessionState` (entidad de esta capacidad, ver [datos](data.md)).
- `SendStatus`, guardado en `BatchRecipient.SendStatus` (entidad del feature [lotes](../lotes/data.md)); sus transiciones las ejecuta esta capacidad al enviar.

## `EmailSessionState` — sesión de Outlook

Valores: `ACTIVA` (la última comprobación dejó sesión iniciada en Edge) y `CADUCADA` (hay que ingresar de nuevo) (`src/FonPrebel/Domain/Enums/EmailSessionState.cs:8-15`). «Sin comprobar» es el nulo de la columna (`EmailConfiguration.SessionState` es `EmailSessionState?`, `src/FonPrebel/Domain/Entities/EmailConfiguration.cs:40`).

```mermaid
stateDiagram-v2
    [*] --> SinComprobar: alta de la fila (SessionState nulo)
    SinComprobar --> ACTIVA: comprobación con sesión activa
    SinComprobar --> CADUCADA: dos intentos de ingreso fallidos
    ACTIVA --> ACTIVA: nueva comprobación con éxito (actualiza la hora)
    ACTIVA --> CADUCADA: dos intentos de ingreso fallidos
    CADUCADA --> CADUCADA: nueva comprobación fallida
    CADUCADA --> ACTIVA: comprobación posterior con sesión activa
    ACTIVA --> SinComprobar: contraseña nueva de la misma cuenta
    CADUCADA --> SinComprobar: contraseña nueva de la misma cuenta
```

| De | A | Disparador | Guarda | Código (`path:line`) |
|---|---|---|---|---|
| nulo | `ACTIVA` | `EnsureSessionAsync` encuentra sesión activa al inspeccionar Edge | `OutlookBrowserGate.SessionActive` | `OutlookSessionService.cs:167-174` → `ActivateAsync` `:301-306` |
| nulo | `ACTIVA` | El analista completa el doble factor tras la inspección inicial | `WaitForSessionAsync` devuelve verdadero | `OutlookSessionService.cs:178-186` → `:306` |
| nulo / `CADUCADA` | `ACTIVA` | `SignInAsync` devuelve `SignedIn` (intento 1 o 2) | `OutlookSignInOutcome.SignedIn` | `OutlookSessionService.cs:201-230` → `:306` |
| nulo / `CADUCADA` | `ACTIVA` | El doble factor pedido durante un intento se completa | `WaitForSessionAsync` devuelve verdadero | `OutlookSessionService.cs:232-243` → `:306` |
| `ACTIVA` / `CADUCADA` | `ACTIVA` | Cualquiera de los casos anteriores en una comprobación posterior | — | mismo camino; escribe `EmailSettingsStore.UpdateSessionStateAsync` `EmailSettingsStore.cs:162-193` |
| nulo / `ACTIVA` / `CADUCADA` | `CADUCADA` | Se agotan los dos intentos de ingreso | `failedAttempts >= MaxSignInAttempts` (`2`) | `OutlookSessionService.cs:201,244-266` |
| nulo / `ACTIVA` | `CADUCADA` | El doble factor de un intento termina sin sesión y el siguiente intento también falla | `WaitForSessionAsync` falso cuenta como intento fallido | `OutlookSessionService.cs:232-251` |
| `ACTIVA` / `CADUCADA` | nulo | Se guarda una contraseña nueva para la misma cuenta activa | `cipher is not null` y cuenta igual (sin distinguir mayúsculas) | `EmailSettingsStore.Saving.cs:68-81` |
| cualquier estado de una fila | (fila nueva en nulo) | Se guarda una cuenta nueva o distinta: la fila anterior queda inactiva y se inserta otra sin `SessionState` | cuenta distinta de la activa | `EmailSettingsStore.Saving.cs:91-111` |

Notas de comportamiento:

- El estado lo escribe un único camino: `OutlookSessionService.MarkSessionAsync` llama a `IEmailCredentialService.UpdateSessionStateAsync` (`src/FonPrebel/Application/Services/OutlookSessionService.cs:315-337`), que delega en `EmailSettingsStore.UpdateSessionStateAsync` (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.cs:162-193`; si no hay fila activa devuelve `InvalidValue` y sólo lo registra, `:174-183`).
- Cancelar una comprobación no escribe nada: la cancelación se propaga y se cierra el navegador (`src/FonPrebel/Application/Services/OutlookSessionService.cs:120-124`; `tests/FonPrebel.Tests/Outlook/OutlookSessionServiceTests.cs:189`).
- Sin cuenta activa o sin contraseña utilizable no se abre Edge y no se toca el estado (`src/FonPrebel/Application/Services/OutlookSessionService.cs:142-157`; `tests/FonPrebel.Tests/Outlook/OutlookSessionServiceTests.cs:210-224`).
- La comprobación manual y la automática usan el mismo motor (`src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:98-141`), así que cada comprobación real reescribe el veredicto y su hora.

### Hallazgos

- **Un fallo de Edge o de credenciales deja el veredicto anterior.** Si la comprobación termina por excepción del navegador (`src/FonPrebel/Application/Services/OutlookSessionService.cs:121-138`) o por `CredentialsUnavailable` (`:142-157`), la base conserva el `SessionState` previo (por ejemplo `ACTIVA`) con su hora vieja. El camino de respaldo de la comprobación de conexión —cuando una tanda tiene tomado el perfil— informa ese estado tal cual (`src/FonPrebel/Infrastructure/Outlook/OutlookSessionConnectionCheck.cs:190-225`), así que puede reportar «Responde» con un veredicto añejo. La intención de §2.30 r5 es que el estado guardado diga cuándo se cayó la sesión y por qué se detuvo la tanda (`Specs/especificacion-fon-prebel.md:1802-1805`).
- **Eliminar o reemplazar el correo no limpia el veredicto de sesión.** `MarkInactive` limpia `PasswordCipher` y `PasswordUpdatedAtUtc`, pero no `SessionState` ni `SessionCheckedAtUtc` (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.Saving.cs:151-157`), así que las filas inactivas conservan el último veredicto; hoy sólo se lee la fila activa (`src/FonPrebel/Infrastructure/Database/EmailSettingsStore.cs:50-58,174`).
- **El envío puede detenerse sin anotar `CADUCADA`.** Si la sesión se vence a mitad de la tanda y la recuperación falla por contraseña no utilizable, `EnsureSessionAsync` devuelve `CredentialsUnavailable` sin escribir la base (`src/FonPrebel/Application/Services/OutlookSessionService.cs:142-157`), mientras el envío se detiene con `StoppedBySession` (`src/FonPrebel/Application/Services/EmailSendingService.cs:265-287`). El estado guardado puede seguir en `ACTIVA` aunque el envío esté detenido por sesión.
- **No hay estado para «comprobación fallida sin veredicto».** El enum sólo tiene `ACTIVA` y `CADUCADA` (`src/FonPrebel/Domain/Enums/EmailSessionState.cs:8-15`) y la base no guarda el motivo del último fallo de comprobación; el motivo vive sólo en el resultado de la sonda y en su mini-log (`src/FonPrebel/Application/Services/ConnectionMonitor.Execution.cs:144-158`).

## `SendStatus` — envío de un destinatario

Valores: `PENDIENTE`, `ENVIANDO`, `ENVIADO`, `FALLIDO` e `INCIERTO` (`src/FonPrebel/Domain/Enums/SendStatus.cs:7-22`). `INCIERTO` representa un resultado desconocido y nunca se informa como enviado (`:3-5,20-21`). La columna es `BatchRecipient.SendStatus` (`src/FonPrebel/Domain/Entities/BatchRecipient.cs:28`); la tabla y el resto de sus columnas están en [lotes — datos](../lotes/data.md).

```mermaid
stateDiagram-v2
    [*] --> PENDIENTE: alta del destinatario en el lote
    PENDIENTE --> ENVIANDO: antes de armar el correo en Outlook web
    PENDIENTE --> FALLIDO: sin PdfPath (código SIN_PDF)
    ENVIANDO --> ENVIADO: Outlook confirma y el compositor se cierra
    ENVIANDO --> FALLIDO: Outlook no pudo enviar (código ENVIO_FALLIDO)
    ENVIANDO --> PENDIENTE: Outlook vuelve a pedir ingreso
    ENVIANDO --> INCIERTO: la tanda siguiente encuentra el envío a medias
    INCIERTO --> INCIERTO: cada tanda lo reafirma con CORRIDA_ANTERIOR
    ENVIADO --> [*]
    FALLIDO --> [*]
    INCIERTO --> [*]
```

| De | A | Disparador | Guarda | Código (`path:line`) |
|---|---|---|---|---|
| — | `PENDIENTE` | Alta de los destinatarios del lote | — | `src/FonPrebel/Application/Services/BatchRecipientService.cs:85` |
| `PENDIENTE` | `ENVIANDO` | Antes de enviar ese correo, persistido uno por uno | el destinatario está en la lista de pendientes | `src/FonPrebel/Application/Services/EmailSendingService.cs:221-224`; `EmailSendingService.Recipients.cs:180-207` (reversa) |
| `PENDIENTE` | `FALLIDO` | El destinatario en la lista no tiene `PdfPath` | `string.IsNullOrWhiteSpace(current.PdfPath)`; código `SIN_PDF` | `EmailSendingService.cs:197-208`; `EmailSendingService.Recipients.cs:209-253` |
| `ENVIANDO` | `ENVIADO` | `SendEmailAsync` devuelve `Sent` (el compositor se cerró) | `Status == ENVIADO` exige `ConfirmedAtUtc` no nulo | `EmailSendingService.cs:302-330` (`:309-310`); `BatchRecipientService.cs:152-159`; `BatchRecipientStore.cs:220-232,248-251`; confirmación en `PlaywrightOutlookBrowser.Send.cs:242-263` |
| `ENVIANDO` | `FALLIDO` | `SendEmailAsync` devuelve `Failed` o lanza excepción | motivo seguro `ENVIO_FALLIDO` | `EmailSendingService.cs:332-341` (y `EmailSendingService.Recipients.cs:31-65`); `EmailSendingService.Recipients.cs:209-253` |
| `ENVIANDO` | `PENDIENTE` | `SendEmailAsync` devuelve `SessionExpired` (Outlook volvió a pedir ingreso) | el estado actual no está confirmado (`CanTransition`) | `EmailSendingService.cs:252-254`; `EmailSendingService.Recipients.cs:179-207`; `RecipientProcessingPolicy.cs:54-55` |
| `ENVIANDO` o `INCIERTO` | `INCIERTO` | Al empezar una tanda nueva, antes de armar la lista | `SendStatus is ENVIANDO or INCIERTO`; código `CORRIDA_ANTERIOR` | `EmailSendingService.cs:132`; `EmailSendingService.Recipients.cs:71-115` (`:79-83,90-91`); `EmailSendText.cs:21-24` |
| `INCIERTO` | `INCIERTO` | Cada tanda posterior vuelve a aplicar la regla anterior aunque no se haya intentado enviar | igual que la fila anterior | `EmailSendingService.Recipients.cs:79-91`; `BatchRecipientStore.cs:242-244` |
| `ENVIANDO` | `ENVIANDO` | No ocurre: la tanda nueva convierte primero lo que quedó a medias en `INCIERTO` | — | `EmailSendingService.Recipients.cs:79-91` |

Reglas del almacén al escribir (`BatchRecipientStore.UpdateSendAsync`, `src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:191-265`):

- `RecipientProcessingPolicy.CanTransition` rechaza cualquier paso a `PENDIENTE` si el estado actual es `ENVIADO` (`src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:50-55`; aplicado en `BatchRecipientStore.cs:220-232`, resultado `BatchOutcome.InvalidSendTransition`).
- `LastAttemptAtUtc` se actualiza con cualquier estado distinto de `PENDIENTE` (`BatchRecipientStore.cs:241-244`).
- `ConfirmedAtUtc` sólo se escribe cuando el estado es `ENVIADO` y llegó una confirmación (`BatchRecipientStore.cs:247-251`); el servicio exige esa confirmación antes de aceptar `ENVIADO` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:152-159`).
- La tanda sólo recorre destinatarios `PENDIENTE` con PDF `GENERADO` y correo no vacío (`EmailSendingService.Recipients.cs:117-152,154-177`; `EmailSendingService.cs:187-190`).

### Hallazgos

- **`FALLIDO` e `INCIERTO` no tienen salida en producción.** `RecipientProcessingPolicy.ResendableStatuses` incluye `PENDIENTE` y `FALLIDO` (`src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:22-24`) y `BatchRecipientService.ListResendableAsync` los devuelve (`src/FonPrebel/Application/Services/BatchRecipientService.cs:177-192`), pero no se encontró consumidor en `src/FonPrebel` (sólo pruebas: `tests/FonPrebel.Tests/Batches/BatchRecipientTests.cs:70`). El envío nunca los vuelve a `PENDIENTE`. La intención de reintentos sigue pendiente (`RecipientProcessingPolicy.cs:14-17,50-52`).
- **El almacén acepta transiciones que la intención no describe.** `CanTransition` sólo impide llegar a `PENDIENTE` desde `ENVIADO` (`src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:54-55`); `UpdateSendAsync` aceptaría `ENVIADO → ENVIANDO`, `FALLIDO → ENVIADO`, etc., porque no hay más guarda (`BatchRecipientStore.cs:220-236`). Hoy ningún camino de producción lo hace, pero la base no lo impediría.
- **`INCIERTO` en cada tanda parece un intento nuevo.** `BatchRecipientStore.cs:242-244` mueve `LastAttemptAtUtc` para cualquier estado distinto de `PENDIENTE`, así que un destinatario que ya estaba `INCIERTO` recibe una fecha de «último intento» nueva en cada corrida aunque no se haya intentado nada (`EmailSendingService.Recipients.cs:79-91`).
- **`SendAttemptCount` nunca se incrementa.** La columna existe (`src/FonPrebel/Domain/Entities/BatchRecipient.cs:31`; `BatchRecipientEntityConfiguration.cs:28`) pero ningún código la escribe ni lee (búsqueda en `src/FonPrebel`); siempre queda en 0.
- **Si falla el guardado de `ENVIANDO`, el correo igual se envía.** `EmailSendingService.cs:221-239` sólo registra un aviso cuando `UpdateSendStatusAsync(ENVIANDO)` falla y continúa; si después falla también el guardado de `ENVIADO` (`:314-321`), la base deja `PENDIENTE` un correo que ya salió y una tanda posterior lo reenviaría.
- **La recuperación de sesión no tiene tope por tanda.** Cada vez que Outlook devuelve `SessionExpired` se reinicia el recorrido desde el primer pendiente tras un `EnsureSessionAsync` (`EmailSendingService.cs:252-300`); si Outlook vence la sesión en cada envío, el bucle sólo termina por cancelación o excepción. La especificación habla de dos intentos de ingreso por recuperación (`Specs/especificacion-fon-prebel.md:1831-1837`), no de un máximo de recuperaciones por tanda.
- **Una falla inesperada puede dejar `ENVIANDO` sin confirmación.** Si la tanda se corta por una excepción fuera del envío de un correo (`EmailSendingService.cs:353-372`), el destinatario en curso queda `ENVIANDO`; la tanda siguiente lo pasa a `INCIERTO` (`EmailSendingService.Recipients.cs:79-91`). Es el comportamiento que describe §2.30 r9.

## Ver también

[README](README.md) · [Datos](data.md) · [Flujos](flows.md) · [Lotes — datos](../lotes/data.md) · [Lotes — flujos](../lotes/flows.md)
