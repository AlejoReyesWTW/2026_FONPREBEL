---
title: Feature lotes — estados y transiciones
owner: TBD
sources:
  - src/FonPrebel/Domain/Enums/**
  - src/FonPrebel/Application/Interfaces/BatchStatusRules.cs
  - src/FonPrebel/Application/Services/BatchService.cs
  - src/FonPrebel/Application/Services/BatchResumeService.cs
  - src/FonPrebel/Application/Services/InterruptedExecutionService.cs
  - src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs
  - src/FonPrebel/Application/Services/EmailSendingService.cs
  - src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs
  - src/FonPrebel/Infrastructure/Database/BatchStore.cs
  - src/FonPrebel/Infrastructure/Database/BatchStateQuery.cs
  - src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs
  - src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionLabels.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Cancel.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Recovery.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunEmail.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Actions.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Load.cs
  - src/FonPrebel/Presentation/ViewModels/ExecutionViewModel.cs
  - tests/FonPrebel.Tests/Batches/BatchResumeTests.cs
  - tests/FonPrebel.Tests/Batches/BatchRecoveryRegressionTests.cs
  - tests/FonPrebel.Tests/Batches/PhaseExecutionStoreTests.cs
verified: 07804d0
status: current
---

# Feature lotes — estados y transiciones

Cuatro enums de estado se persisten en las tablas de esta feature:
`BatchStatus` en `Batch` y `BatchExecution`, y `PhaseStatus`, `PdfStatus` y `SendStatus` en `PhaseExecution` y
`BatchRecipient` (`src/FonPrebel/Infrastructure/Database/Configurations/BatchEntityConfiguration.cs:21-24`;
`src/FonPrebel/Infrastructure/Database/Configurations/BatchExecutionEntityConfiguration.cs:20-23`; `src/FonPrebel/Infrastructure/Database/Configurations/PhaseExecutionEntityConfiguration.cs:20-23`;
`src/FonPrebel/Infrastructure/Database/Configurations/BatchRecipientEntityConfiguration.cs:20-27`). Los estados se guardan en `TEXT` con el nombre del valor
(`src/FonPrebel/Infrastructure/Database/Configurations/EnumTextConversion.cs:12-14`). La intención viene del
Anexo F.8 y de §2.8 del spec (`Specs/especificacion-fon-prebel.md:3110-3122`, `:411-439`).

## Estado del lote y de la ejecución (`BatchStatus`)

El lote y su ejecución se escriben en el mismo `SaveChanges`
(`src/FonPrebel/Infrastructure/Database/BatchStore.cs:128-135,222,285-288,330-333`), así que el diagrama vale
para los dos.

```mermaid
stateDiagram-v2
    [*] --> LISTO: creación del lote y de la ejecución 1
    LISTO --> EJECUTANDO: inicio de la ejecución
    EJECUTANDO --> LISTO: fin de la fase 3, el lote espera el envío
    EJECUTANDO --> VALIDANDO_RECUPERACION: REANUDAR sobre la ejecución interrumpida
    PAUSADO_POR_INCONSISTENCIA --> VALIDANDO_RECUPERACION: REANUDAR otra vez
    LISTO_PARA_REANUDAR --> VALIDANDO_RECUPERACION: REANUDAR otra vez
    VALIDANDO_RECUPERACION --> LISTO_PARA_REANUDAR: todas las huellas coinciden
    VALIDANDO_RECUPERACION --> PAUSADO_POR_INCONSISTENCIA: huella distinta, faltante o sin huellas
    LISTO_PARA_REANUDAR --> EJECUTANDO: reanudación que agrega la ejecución siguiente
    EJECUTANDO --> COMPLETADO: fin de la fase 4
    EJECUTANDO --> CANCELADO_POR_ANALISTA: cancelar la corrida viva o la interrumpida
    COMPLETADO --> [*]
    CANCELADO_POR_ANALISTA --> [*]
    CANCELADO --> [*]
    note right of CANCELADO
        Ningún camino del código escribe CANCELADO
    end note
    note right of EJECUTANDO
        SetStateAsync no valida el estado de origen:
        cualquier estado puede pasar a cualquier otro
    end note
```

| Desde | Hasta | Disparador | Guarda | Código |
|---|---|---|---|---|
| — | `LISTO` (lote y ejecución 1) | creación del lote | periodo válido y usuario de Windows presente | `BatchService.BuildBatch` (`src/FonPrebel/Application/Services/BatchService.cs:271,280`); validaciones en `:52-64` |
| `LISTO` | `EJECUTANDO` | INICIAR / apertura del lote de la corrida | `execution.Status == LISTO`; si no, `InvalidExecutionState` | `RunBatchRecorder.OpenAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:123-130`) → `BatchStore.StartExecutionAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:121-135`) |
| `EJECUTANDO` | `LISTO` | fin de la fase 3: el lote queda esperando el envío | el lote de la corrida existe en memoria | `ExecutionViewModel.KeepBatchOpenForSendingAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunEmail.cs:328-350`) → `RunBatchRecorder.MarkAwaitingSendingAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:206-209`) → `BatchStore.SetStateAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:328-333`) |
| `EJECUTANDO` / `PAUSADO_POR_INCONSISTENCIA` / `LISTO_PARA_REANUDAR` | `VALIDANDO_RECUPERACION` | REANUDAR en la pantalla | existe una ejecución recuperable: última del lote, de un lote no terminal | `BatchResumeService.ValidateAsync` (`src/FonPrebel/Application/Services/BatchResumeService.cs:51-71`); búsqueda en `BatchStateQuery.FindResumableAsync` (`src/FonPrebel/Infrastructure/Database/BatchStateQuery.cs:111-145`) |
| `VALIDANDO_RECUPERACION` | `LISTO_PARA_REANUDAR` | fin de la comparación de huellas | la ejecución tiene huellas registradas y todas son `Matches` | `BatchResumeService.ValidateAsync` (`src/FonPrebel/Application/Services/BatchResumeService.cs:101-113`); regla en `FindProblem` (`:147-158`) |
| `VALIDANDO_RECUPERACION` | `PAUSADO_POR_INCONSISTENCIA` | fin de la comparación de huellas | `VerifyAsync` falla, o no hay huellas, o alguna es `Modified`/`Unavailable` | `BatchResumeService.PauseAsync` (`src/FonPrebel/Application/Services/BatchResumeService.cs:165-209`); escribe con `CancellationToken.None` (`:174`) |
| `LISTO_PARA_REANUDAR` | `EJECUTANDO` (ejecución n+1) | reanudar de verdad | lote en `LISTO_PARA_REANUDAR` y su última ejecución recuperable, revalidado en el servicio | `BatchService.ResumeAsync` (`src/FonPrebel/Application/Services/BatchService.cs:130-165`) → `BatchStore.AddResumeExecutionAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:197-224`); **sin llamador de producción** |
| cualquier estado no terminal de la ejecución anterior | `COMPLETADO` (ejecución anterior) | al agregar la ejecución n+1 | la ejecución anterior es la última del lote | `BatchStore.AddResumeExecutionAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:210-214`); si el número ya existe, `InvalidExecutionState` (`:229-238`) |
| `EJECUTANDO` | `COMPLETADO` | la fase 4 termina con `EmailSendRunOutcome.Completed` | — | `ExecutionViewModel.ApplyEmailResultAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunEmail.cs:220-240`) → `CloseBatchAsCompletedAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Discard.cs:111-140`) → `RunBatchRecorder.CloseAsCompletedAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:215-218`) → `BatchStore.CloseExecutionAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:273-292`) |
| `EJECUTANDO` | `CANCELADO_POR_ANALISTA` | «Cancelar y deshacer» / «Detener aquí» en la corrida viva | ejecución no terminal | `ExecutionViewModel.HonourCancelAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Cancel.cs:146-189`) → `CloseBatchAsCancelledByAnalystAsync` (`:210-248`) → `RunBatchRecorder.CloseAsCancelledByAnalystAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:197-200`) |
| `EJECUTANDO` | `CANCELADO_POR_ANALISTA` | cancelar la corrida interrumpida | la última ejecución está en `EJECUTANDO` y ningún proceso vivo la registra | `InterruptedExecutionService.Detect` (`src/FonPrebel/Application/Services/InterruptedExecutionService.cs:63-92`) y `CancelAsync` (`:95-141`) |
| cualquier estado | cualquier estado | `IBatchService.SetStateAsync` | sólo `Enum.IsDefined(status)` | `BatchService.SetStateAsync` (`src/FonPrebel/Application/Services/BatchService.cs:218-231`) → `BatchStore.SetStateAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:305-337`) |

Estados terminales: `COMPLETADO`, `CANCELADO`, `CANCELADO_POR_ANALISTA`
(`src/FonPrebel/Application/Interfaces/BatchStatusRules.cs:15-16`); recuperables: `EJECUTANDO`,
`PAUSADO_POR_INCONSISTENCIA`, `LISTO_PARA_REANUDAR` (`:23-26`).

## Estado de la fase (`PhaseStatus`)

```mermaid
stateDiagram-v2
    [*] --> PENDIENTE: PhaseCatalog.CreatePending crea las cinco filas
    PENDIENTE --> EN_EJECUCION: StartAsync de la fase
    EN_EJECUCION --> COMPLETADA: CloseAsync con COMPLETADA
    EN_EJECUCION --> FALLIDA: CloseAsync con FALLIDA y su código
    EN_EJECUCION --> CANCELADA: CloseAsync con CANCELADA
    PENDIENTE --> COMPLETADA: cierre sin inicio previo
    PENDIENTE --> FALLIDA: cierre sin inicio previo
    PENDIENTE --> CANCELADA: cierre sin inicio previo
    COMPLETADA --> [*]
    FALLIDA --> [*]
    CANCELADA --> [*]
    ESPERANDO_CONFIRMACION --> [*]
    note right of ESPERANDO_CONFIRMACION
        Declarado y pintado, pero ningún camino lo escribe
    end note
    note right of COMPLETADA
        Una fase cerrada no se reabre:
        StartAsync y CloseAsync la dejan igual
    end note
```

| Desde | Hasta | Disparador | Guarda | Código |
|---|---|---|---|---|
| — | `PENDIENTE` | creación del lote (5 filas) o ejecución de reanudación | siempre cinco fases, números 1 a 5 | `PhaseCatalog.CreatePending` (`src/FonPrebel/Domain/ValueObjects/PhaseCatalog.cs:13-22`), usada en `BatchService.BuildBatch` (`src/FonPrebel/Application/Services/BatchService.cs:282`) y `BatchStore.AddResumeExecutionAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:204`) |
| `PENDIENTE` (o `EN_EJECUCION`) | `EN_EJECUCION` | la corrida entra a la fase | fila existente y no cerrada; `StartedAtUtc ??= ahora`, `TotalCount ??` | `PhaseExecutionStore.StartAsync` (`src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:69-76`); validaciones en `PhaseExecutionService.StartAsync` (`src/FonPrebel/Application/Services/PhaseExecutionService.cs:34-51`: fase 1–5, universo ≥ 0); llamadas desde `RunBatchRecorder.StartPhaseAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:157-163`) |
| `PENDIENTE` / `EN_EJECUCION` | `COMPLETADA` | la fase hizo su trabajo | estado de cierre válido; `ProcessedCount` y `TotalCount` ≥ 0 | `PhaseExecutionStore.CloseAsync` (`src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:117-133`); validación en `PhaseExecutionService.CloseAsync` (`src/FonPrebel/Application/Services/PhaseExecutionService.cs:69-94`); invocación por `RunBatchRecorder.CloseCompletedAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:166-171`) |
| `PENDIENTE` / `EN_EJECUCION` | `FALLIDA` | la fase falla o se rechaza | `LastErrorCode` obligatorio; avance se guarda en 0 | `RunBatchRecorder.CloseFailedAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:184-190`); código obligatorio en `src/FonPrebel/Application/Services/PhaseExecutionService.cs:81-84` |
| `PENDIENTE` / `EN_EJECUCION` | `CANCELADA` | cancelación del analista o fase omitida o corrida interrumpida cancelada | — | `RunBatchRecorder.CloseCancelledAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:174-181`); `ExecutionViewModel.HonourCancelAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Cancel.cs:167`); `InterruptedExecutionService.ClosePhaseAsync` (`src/FonPrebel/Application/Services/InterruptedExecutionService.cs:153-165`) |
| cerrada (`COMPLETADA`/`FALLIDA`/`CANCELADA`) | sin cambio | repetir `StartAsync` o `CloseAsync` | la fila ya está cerrada | `PhaseExecutionStore.AlreadyClosed` (`src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:69-72,117-120,162-171`); fijado por `tests/FonPrebel.Tests/Batches/PhaseExecutionStoreTests.cs:59,102` |

## Estado del PDF del jubilado (`PdfStatus`)

```mermaid
stateDiagram-v2
    [*] --> PENDIENTE: registro del destinatario
    PENDIENTE --> GENERADO: PDF escrito y cifrado
    PENDIENTE --> FALLIDO: no se pudo generar o no hay documento
    FALLIDO --> GENERADO: la corrida siguiente sí lo escribe
    GENERADO --> FALLIDO: una actualización posterior lo marca fallido
    PENDIENTE --> DESCARTADO: cancelar y deshacer
    GENERADO --> DESCARTADO: cancelar y deshacer
    FALLIDO --> DESCARTADO: cancelar y deshacer
    DESCARTADO --> GENERADO: actualización posterior
    note right of DESCARTADO
        UpdatePdfAsync no valida el origen:
        cualquier estado puede pasar a cualquier otro
    end note
```

| Desde | Hasta | Disparador | Guarda | Código |
|---|---|---|---|---|
| — | `PENDIENTE` | registro de los jubilados del lote | cédula no vacía y no repetida en el lote | `BatchRecipientService.RegisterAsync` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:58-88`), invocado desde `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:157-164` |
| `PENDIENTE` / `FALLIDO` | `GENERADO` | el PDF se generó y se guardó | `file.Saved` | `ExecutionViewModel.SavePdfStatusAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:86-100`) → `BatchRecipientStore.UpdatePdfAsync` (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:162-174`) |
| `PENDIENTE` / `FALLIDO` | `FALLIDO` | el PDF no se pudo escribir, o el jubilado no tiene documento | motivo siempre presente | mismo camino con `PdfStatus.FALLIDO` (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:90`) y `SaveWithoutDocumentStatusAsync` (`:103-126`) |
| `PENDIENTE` / `GENERADO` / `FALLIDO` | `DESCARTADO` | «Cancelar y deshacer» y cancelación de corrida interrumpida | `HasDiscardablePdf`: no estar ya `DESCARTADO` y tener `GENERADO` o un `PdfPath` existente | `BatchDiscardService.MovePdfsAsync` (`src/FonPrebel/Application/Services/BatchDiscardService.cs:105-129`); guarda en `:282-285` |
| cualquier estado | cualquier estado | `IBatchRecipientService.UpdatePdfStatusAsync` | sólo cédula normalizada no vacía y `Enum.IsDefined(status)` | `BatchRecipientService.UpdatePdfStatusAsync` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:112-134`) → `BatchRecipientStore.UpdatePdfAsync` (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:135-188`) |

## Estado del envío del correo (`SendStatus`)

```mermaid
stateDiagram-v2
    [*] --> PENDIENTE: registro del destinatario
    PENDIENTE --> ENVIANDO: antes de abrir el correo
    ENVIANDO --> ENVIADO: confirmación del mecanismo de envío
    ENVIANDO --> FALLIDO: fallo conocido
    ENVIANDO --> PENDIENTE: sesión de Outlook vencida, se revierte
    ENVIANDO --> INCIERTO: corrida anterior cortada a medias
    INCIERTO --> INCIERTO: se reclasifica como incierto
    note right of ENVIADO
        CanTransition solo impide volver a PENDIENTE:
        ENVIADO a ENVIANDO o FALLIDO sigue permitido
    end note
```

| Desde | Hasta | Disparador | Guarda | Código |
|---|---|---|---|---|
| — | `PENDIENTE` | registro de los jubilados del lote | — | `BatchRecipientService.RegisterAsync` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:85`) |
| `PENDIENTE` | `ENVIANDO` | la tanda toma el destinatario | PDF `GENERADO`, correo presente y estado `PENDIENTE` | `src/FonPrebel/Application/Services/EmailSendingService.cs:187,221-238`; filtro en `src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs:173-176` |
| `ENVIANDO` | `ENVIADO` | Outlook confirma el envío | `ConfirmedAtUtc` obligatorio; sin él `ConfirmationRequired` y no se escribe | `src/FonPrebel/Application/Services/EmailSendingService.cs:302-327`; guarda en `BatchRecipientService.UpdateSendStatusAsync` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:152-158`) |
| `ENVIANDO` | `FALLIDO` | fallo conocido del envío o jubilado sin `PdfPath` | código y motivo | `src/FonPrebel/Application/Services/EmailSendingService.cs:201-208,338-339` → `src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs:209-243` |
| `ENVIANDO` | `PENDIENTE` | la sesión de Outlook venció y se reintenta la sesión | — | `EmailSendingService.RevertToPendingAsync` (`src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs:179-207`) |
| `ENVIANDO` / `INCIERTO` | `INCIERTO` | al iniciar la tanda, lo que quedó a medias de una corrida anterior | — | `EmailSendingService.MarkHalfwayAsUncertainAsync` (`src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs:71-115`) |
| `ENVIADO` | `PENDIENTE` | tentativa de reenvío | **rechazada** con `InvalidSendTransition`; la fila no cambia | `RecipientProcessingPolicy.CanTransition` (`src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:54-55`) → `BatchRecipientStore.UpdateSendAsync` (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:219-232`); fijado por `tests/FonPrebel.Tests/Batches/BatchRecoveryRegressionTests.cs:180` |

## Findings

1. **`SetStateAsync` no valida el estado de origen** (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:305-337`;
   única guarda `Enum.IsDefined` en `src/FonPrebel/Application/Services/BatchService.cs:223`). Permite reabrir un
   lote `COMPLETADO` como `EJECUTANDO`, mientras `CloseExecutionAsync` sí rechaza una ejecución ya cerrada
   (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:273-280`). El Anexo F.8 exige que no se pase a
   `EJECUTANDO` con validaciones pendientes o errores sin resolver (`Specs/especificacion-fon-prebel.md:3122`).
2. **`CANCELADO` nunca se escribe**: el enum lo declara (`src/FonPrebel/Domain/Enums/BatchStatus.cs:27-28`) y el
   Anexo F.10 dice que cancelar una ejecución interrumpida deja el estado `CANCELADO`
   (`Specs/especificacion-fon-prebel.md:3149`), pero el código escribe `CANCELADO_POR_ANALISTA`
   (`src/FonPrebel/Application/Services/InterruptedExecutionService.cs:107-109`). Dos estados compiten para el
   mismo hecho.
3. **Una ejecución interrumpida se cierra como `COMPLETADO` al reanudar**: `AddResumeExecutionAsync` marca la
   ejecución anterior `COMPLETADO` sin distinguir si venía de `EJECUTANDO`, `PAUSADO_POR_INCONSISTENCIA` o
   `LISTO_PARA_REANUDAR` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:210-214`). El Anexo F.6 separa lo
   completado de lo que quedó a medias (`Specs/especificacion-fon-prebel.md:3083-3094`), y F.3 pide distinguir
   pendiente, en ejecución, completado, fallido y pendiente de revisión (`Specs/especificacion-fon-prebel.md:3046`).
4. **Transición hacia atrás `EJECUTANDO → LISTO` al terminar la fase 3**
   (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:202-209`), usada para que el lote no
   parezca interrumpido mientras espera el envío
   (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunEmail.cs:323-327`). El Anexo F.8 define
   `LISTO` como «todavía no se ha iniciado el procesamiento» (`Specs/especificacion-fon-prebel.md:3114`): el mismo
   valor significa dos cosas para el analista y para `BatchStateQuery.GetActiveBatchAsync`
   (`src/FonPrebel/Infrastructure/Database/BatchStateQuery.cs:59-67`).
5. **`PAUSADO_POR_INCONSISTENCIA` y `LISTO_PARA_REANUDAR` no tienen salida**: `InterruptedExecutionService.Detect`
   sólo reconoce la última ejecución en `EJECUTANDO`
   (`src/FonPrebel/Application/Services/InterruptedExecutionService.cs:70`), así que la pantalla no ofrece ni
   cancelar ni descartar un lote pausado: sólo revalidar o iniciar una corrida nueva, que crea otro lote
   (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Recovery.cs:52-58`;
   `src/FonPrebel/Presentation/ViewModels/ExecutionViewModel.cs:191-195`). El Anexo F.5 prevé que la ejecución se
   cancele si el recurso no vuelve (`Specs/especificacion-fon-prebel.md:3067`).
6. **`LISTO_PARA_REANUDAR → EJECUTANDO` no ocurre en la aplicación**: `IBatchService.ResumeAsync` no tiene
   llamadores de producción (sólo pruebas: `tests/FonPrebel.Tests/Batches/BatchResumeTests.cs:134,160,184`); la
   pantalla valida y se detiene ahí (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Actions.cs:44-52`;
   `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Load.cs:74-77`).
7. **`PhaseStatus.ESPERANDO_CONFIRMACION` nunca se escribe**: declarado en
   `src/FonPrebel/Domain/Enums/PhaseStatus.cs:15-16` y pintado en `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionLabels.cs:112`,
   pero la confirmación del analista no se persiste como estado; el Anexo F.3 pide registrar el «pendiente de
   revisión» (`Specs/especificacion-fon-prebel.md:3046`).
8. **Una fase se puede cerrar sin haberse iniciado**: `PhaseExecutionStore.CloseAsync` sólo mira que la fila no
   esté cerrada (`src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:117-120`). Pasa en la práctica: la
   fase 3 omitida se cierra `CANCELADA` antes de cualquier `StartAsync`
   (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:76-86` frente a `:119`), y la
   cancelación de una corrida interrumpida cierra como `CANCELADA` la primera fase no completada aunque nunca haya
   empezado (`src/FonPrebel/Application/Services/InterruptedExecutionService.cs:171-194,153-165`).
9. **`BatchRecipientStore.UpdatePdfAsync` no valida transiciones**
   (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:162-174`): un PDF `DESCARTADO` puede volver a
   `GENERADO` o `PENDIENTE`, y un `GENERADO` puede volver a `PENDIENTE`, con lo que pasa a ser regenerable
   (`RecipientProcessingPolicy.CanRegeneratePdf`, `src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:27-34`).
   El dominio declara que un PDF confirmado nunca se regenera (`src/FonPrebel/Domain/Enums/PdfStatus.cs:3-6`).
10. **`SendStatus`: `ENVIADO` sólo está protegido contra `PENDIENTE`**:
    `RecipientProcessingPolicy.CanTransition` devuelve verdadero para cualquier destino distinto de `PENDIENTE`
    (`src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:54-55`), así que el almacén acepta
    `ENVIADO → ENVIANDO`, `ENVIADO → FALLIDO` e `ENVIADO → INCIERTO`
    (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:220-232`). El §2.8 regla 6 prohíbe reenviar un
    correo confirmado (`Specs/especificacion-fon-prebel.md:423-424`).
11. **`FALLIDO` e `INCIERTO` no se reintentan**: `ListResendableAsync` incluye `FALLIDO` y excluye `INCIERTO`
    (`src/FonPrebel/Application/Services/BatchRecipientService.cs:177-194`;
    `src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:15-24`), pero la tanda sólo toma destinatarios
    `PENDIENTE` (`src/FonPrebel/Application/Services/EmailSendingService.cs:187`;
    `src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs:176`). El §2.8 regla 7 pide poder gestionar pendientes y fallidos con
    reintentos controlados (`Specs/especificacion-fon-prebel.md:425-426`).
12. **Campos de error compartidos entre el PDF y el envío**: `UpdatePdfAsync` escribe `LastErrorMessage` pero no
    `LastErrorCode` (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:172`), mientras el envío escribe
    los dos (`:237-238`), así que un fallo de PDF deja el código de un fallo de envío anterior y reemplaza su
    mensaje. El propio campo se declara «código estable del último error» (`src/FonPrebel/Domain/Entities/BatchRecipient.cs:39-40`).

> Inferred: los puntos 2, 3 y 4 parecen decisiones tomadas antes de cerrar el diseño del Anexo F y no un descuido
> de implementación (los tres tienen comentarios que citan el spec y describen el comportamiento a propósito:
> `src/FonPrebel/Application/Services/InterruptedExecutionService.cs:14-17`; `src/FonPrebel/Infrastructure/Database/BatchStore.cs:207-209`; `src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:202-205`); conviene que el
> owner confirme si el spec o el código es la fuente de verdad.

## Open questions

- Cuál es la fuente de verdad entre `CANCELADO` (Anexo F.8/F.10) y `CANCELADO_POR_ANALISTA` (§2.27), y si el
  segundo debe quedar documentado en el spec — `TBD (owner: TBD)`.
- Si un lote pausado por inconsistencia o listo para reanudar debe poder cancelarse o cerrarse, y con qué
  transición — `TBD (owner: TBD)`.
- Si la ejecución anterior a una reanudación debe cerrarse con un estado distinto de `COMPLETADO` — `TBD (owner: TBD)`.
- Si el lote que espera el envío de la fase 4 debe seguir diciendo `LISTO` o necesita un estado propio
  (`Specs/especificacion-fon-prebel.md:3110-3122`) — `TBD (owner: TBD)`.
- Si `ESPERANDO_CONFIRMACION` debe persistirse cuando la fase 2 espera la confirmación de escritura — `TBD (owner: TBD)`.
- Quién es dueño de la política de reintentos de envíos `FALLIDO` e `INCIERTO` (`Specs/especificacion-fon-prebel.md:2165-2177`)
  — `TBD (owner: TBD)`; ver también [correo](../correo/README.md).
