---
title: Feature lotes — flujos críticos
owner: TBD
sources:
  - src/FonPrebel/Presentation/ViewModels/ExecutionViewModel.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.*.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionStateReader.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/RunProgress.cs
  - src/FonPrebel/Application/Services/BatchService.cs
  - src/FonPrebel/Application/Services/BatchResumeService.cs
  - src/FonPrebel/Application/Services/BatchDiscardService.cs
  - src/FonPrebel/Application/Services/BatchRecipientService.cs
  - src/FonPrebel/Application/Services/PhaseExecutionService.cs
  - src/FonPrebel/Application/Services/InputFingerprintService.cs
  - src/FonPrebel/Application/Services/InterruptedExecutionService.cs
  - src/FonPrebel/Application/Services/EmailSendingService.cs
  - src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs
  - src/FonPrebel/Application/Services/LiveRunRegistry.cs
  - src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs
  - src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs
  - src/FonPrebel/Application/Execution/**
  - src/FonPrebel/Domain/Enums/**
  - src/FonPrebel/Domain/ValueObjects/PhaseCatalog.cs
  - src/FonPrebel/Infrastructure/Database/BatchStore.cs
  - src/FonPrebel/Infrastructure/Database/BatchStateQuery.cs
  - src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs
  - src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs
  - tests/FonPrebel.Tests/Batches/**
  - tests/FonPrebel.Tests/Configuration/DiscardedFolderPolicyTests.cs
  - tests/FonPrebel.Tests/Presentation/ExecutionRunBatchTests.cs
  - tests/FonPrebel.Tests/Presentation/ExecutionRunTests.cs
  - tests/FonPrebel.Tests/Presentation/ExecutionCancelTests.cs
  - tests/FonPrebel.Tests/Presentation/ExecutionSendEmailsTests.cs
  - tests/FonPrebel.Tests/Presentation/ExecutionPdfEmailTests.cs
  - tests/FonPrebel.Tests/Presentation/StaleExecutionTests.cs
  - tests/FonPrebel.Tests/Presentation/InterruptedCancelRestoreTests.cs
verified: 07804d0
status: current
---

# Feature lotes — flujos críticos

La corrida la orquesta `ExecutionViewModel` desde la pantalla Ejecución
(`src/FonPrebel/Presentation/ViewModels/ExecutionViewModel.cs:15-35`); el registro en la base lo hace
`RunBatchRecorder` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:7-21`). Los estados y
sus transiciones están en [states](states.md); las tablas, en [data](data.md).

## 1. Crear el lote y arrancar la ejecución

```mermaid
sequenceDiagram
    autonumber
    actor A as Analista
    participant VM as ExecutionViewModel
    participant RC as RunBatchRecorder
    participant BS as BatchService
    participant FP as InputFingerprintService
    participant PH as PhaseExecutionService
    participant DB as FonPrebel.db
    A->>VM: INICIAR
    VM->>VM: lee y cuenta la BASE y la PLANILLA
    VM->>RC: OpenAsync(Base, Planilla, filas)
    RC->>BS: CreateAsync(periodo del mes, usuario de Windows)
    BS->>DB: Batch LISTO + BatchExecution 1 + 5 PhaseExecution PENDIENTE
    alt no se pudo crear el lote
        BS-->>RC: DuplicateCode tras 3 intentos o StorageUnavailable
        RC-->>VM: motivo
        VM-->>A: la corrida se detiene antes de escribir
    else lote creado
        RC->>BS: StartExecutionAsync(ejecucion 1)
        BS->>DB: Batch y BatchExecution a EJECUTANDO
        RC->>FP: CaptureAsync(Consolidated = BASE, AnalystFile = PLANILLA)
        FP->>DB: ExecutionInputFingerprint con SHA-256, tamano y fecha
        alt un archivo no se pudo leer
            FP-->>RC: InputNotAvailable
            RC-->>VM: motivo
            VM-->>A: la corrida se detiene antes de escribir
        else huellas guardadas
            RC->>PH: StartAsync(fase 1, filas contadas)
            PH->>DB: PhaseExecution 1 a EN_EJECUCION con TotalCount
            RC-->>VM: codigo del lote y numero de ejecucion
            VM-->>A: encabezado del lote y fase 1 en curso
        end
    end
```

- El periodo del lote sale del reloj local al abrir el lote (`DateTime.Now`), y `CreatedBy` es
  `Environment.UserName` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:105-112`). El
  servicio valida año 1–9999, mes 1–12 y usuario no vacío
  (`src/FonPrebel/Application/Services/BatchService.cs:52-64`).
- El código del lote se genera con el patrón provisional y, si choca con uno existente, se reintenta hasta 3
  veces (`src/FonPrebel/Application/Services/BatchService.cs:21,66-93`); la unicidad la impone además el índice
  `IX_Batch_Code` (`src/FonPrebel/Infrastructure/Database/Configurations/BatchEntityConfiguration.cs:29`).
- Las huellas se calculan sobre el contenido de los dos archivos que la fase 1 ya leyó, con `SHA-256` en
  streaming, tamaño y fecha de modificación
  (`src/FonPrebel/Application/Services/FileFingerprintReader.cs:42-59`).
- **Fallo parcial**: si el lote se creó y la captura de huellas falla, la corrida se detiene pero el lote queda
  `EJECUTANDO` en la base (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:108-147`;
  `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunBatch.cs:49-63`); al no haber proceso vivo, la próxima lectura lo detecta como corrida
  interrumpida (flujo 5), y la validación de recuperación lo pausa porque no hay huellas registradas
  (`src/FonPrebel/Application/Services/BatchResumeService.cs:147-153`).
- Las corridas vivas de la sesión se marcan en memoria para que la base pueda decir `EJECUTANDO` sin que el lote
  se confunda con una corrida interrumpida
  (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunBatch.cs:68-73`; `src/FonPrebel/Application/Services/LiveRunRegistry.cs:14-45`).
- Fijado por `tests/FonPrebel.Tests/Presentation/ExecutionRunBatchTests.cs:31,74,117,195` y
  `tests/FonPrebel.Tests/Batches/BatchCreationTests.cs:16,44,64,76`.

## 2. Correr una fase y registrar su resultado (fase → subproceso)

```mermaid
sequenceDiagram
    autonumber
    participant VM as ExecutionViewModel
    participant RP as RunProgress
    participant PH as PhaseExecutionService
    participant W as Excel, PDF o correo
    participant DB as FonPrebel.db
    VM->>VM: Begin de la fila visible y EnterPhase
    VM->>PH: StartAsync(fase, universo)
    PH->>DB: PhaseExecution a EN_EJECUCION con StartedAtUtc y TotalCount
    VM->>W: hace el trabajo paso por paso
    W-->>VM: resultado o fallo
    VM->>RP: MarkClosed por cada subproceso cumplido
    alt el trabajo termino bien
        VM->>PH: CloseAsync(fase, COMPLETADA, avance, universo)
    else faltan columnas, no hay trabajo o la escritura se rechaza
        VM->>PH: CloseAsync(fase, FALLIDA, codigo, motivo)
    else el analista cancela o la fase se omite
        VM->>PH: CloseAsync(fase, CANCELADA, codigo, motivo)
    end
    PH->>DB: PhaseExecution con FinishedAtUtc, avance y error si lo hubo
    opt la fila ya estaba cerrada
        PH->>DB: no cambia nada y responde exito con detalle
    end
```

| Fase | Subprocesos (`SubprocessCatalog`) | Dónde se cierran | Códigos de fallo que la fase escribe |
|---|---|---|---|
| 1 — Lectura | 5 (`src/FonPrebel/Application/Execution/SubprocessCatalog.cs:16-20`) | `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunBatch.cs:297,231,267,273` | `ARCHIVO_ABIERTO` (`:256`); `INESPERADO` (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:169`) |
| 2 — Completado | 8 (`src/FonPrebel/Application/Execution/SubprocessCatalog.cs:22-29`) | `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:44-45,119,159-162,187` | `COLUMNAS` (`:67`); `SIN_COMPLETAR` (`:83`); `ESCRITURA_NO_CONFIRMADA` (`:110`); `ESCRITURA_RECHAZADA` (`:145`) |
| 3 — PDFs | 5 (`src/FonPrebel/Application/Execution/SubprocessCatalog.cs:31-35`) | `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:151,196-198,213,228` | `COLUMNAS` (`:103`); `SIN_PIEZAS` (`:129`); `SIN_LOTE` (`:134`); `CARPETA` (`:147`); `DESTINATARIOS` (`:173`); `PDF_INCOMPLETO` (`:224`); `LECTURA` (`:255`); omitida (`:80,112`) |
| 4 — Correos | 4 (`src/FonPrebel/Application/Execution/SubprocessCatalog.cs:37-40`) | `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunEmail.cs:205-206,221-224` | `SESION_CADUCADA` (`:210`); `ENVIO` (`:245`); `INESPERADO` (`:152`) |
| 5 — Informe | 3 (`src/FonPrebel/Application/Execution/SubprocessCatalog.cs:42-44`) | no se ejecuta en la corrida (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:83-86`) | — |

- El motivo de error se guarda recortado a 1000 caracteres y el código a 40; una fase `FALLIDA` sin código se
  rechaza y no se guarda nada (`src/FonPrebel/Application/Services/PhaseExecutionService.cs:19,69-94`).
- **Un fallo de fase no cambia el estado del lote**: la corrida termina, se marca como no viva
  (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:173-183`) y el lote queda
  `EJECUTANDO` en la base; la próxima lectura lo trata como corrida interrumpida (flujo 5).
- **Reintento de cierre**: cerrar dos veces la misma fase no cambia el resultado ni las horas; un fallo no se
  convierte en éxito (`src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:117-120,162-171`;
  `tests/FonPrebel.Tests/Batches/PhaseExecutionStoreTests.cs:59,102`).
- Una base inaccesible o sin migrar vuelve como `StorageUnavailable` y nunca como excepción a la pantalla
  (`src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:82-89`).
- Fijado por `tests/FonPrebel.Tests/Presentation/ExecutionRunBatchTests.cs:117,166` y
  `tests/FonPrebel.Tests/Presentation/ExecutionRunTests.cs:129,145,161,177,214,235`.

## 3. Cerrar el lote: espera de envío y cierre `COMPLETADO`

```mermaid
sequenceDiagram
    autonumber
    actor A as Analista
    participant VM as ExecutionViewModel
    participant RC as RunBatchRecorder
    participant BS as BatchService
    participant EM as EmailSendingService
    participant DB as FonPrebel.db
    VM->>RC: MarkAwaitingSendingAsync al terminar la fase 3
    RC->>BS: SetStateAsync(ejecucion, LISTO)
    BS->>DB: Batch y BatchExecution a LISTO
    A->>VM: ENVIAR CORREOS, habilitado con fase 3 COMPLETADA
    VM->>RC: StartPhaseAsync(4, correos disponibles)
    VM->>EM: SendBatchAsync(lote, punto de control entre correos)
    EM->>DB: BatchRecipient.SendStatus por destinatario
    alt la tanda termina con Completed
        VM->>RC: CloseAsCompletedAsync
        RC->>BS: CloseExecutionAsync(ejecucion, COMPLETADO)
        BS->>DB: Batch y BatchExecution COMPLETADO con FinishedAtUtc
    else sesion vencida o fallo de la tanda
        VM->>RC: CloseFailedAsync(4, codigo, motivo)
        Note over VM,DB: el lote queda en LISTO, no terminal y no recuperable
    end
```

- El botón «Enviar correos» exige fase 3 `COMPLETADA` en el lote persistido, el lote en `LISTO`, al menos un
  jubilado con PDF `GENERADO` y correo, y un correo activo configurado
  (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.EmailSend.cs:53-63,203-223`).
- Por qué `LISTO` y no `EJECUTANDO` mientras espera el envío: para que el lote no se confunda con una corrida
  interrumpida al abrir la aplicación
  (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunEmail.cs:323-327`); ver el hallazgo
  correspondiente en [states](states.md#findings).
- Fijado por `tests/FonPrebel.Tests/Presentation/ExecutionSendEmailsTests.cs:22,77,113` y
  `tests/FonPrebel.Tests/Presentation/ExecutionPdfEmailTests.cs:19,46`.

## 4. Cancelar la corrida viva («Cancelar y deshacer» y «Detener aquí»)

```mermaid
sequenceDiagram
    autonumber
    actor A as Analista
    participant VM as ExecutionViewModel
    participant PH as PhaseExecutionService
    participant DS as BatchDiscardService
    participant BS as BatchService
    participant DB as FonPrebel.db
    A->>VM: CANCELAR o Detener aqui
    VM->>VM: modal de confirmacion
    A-->>VM: confirma
    VM->>VM: IsCancelRequested = true y _stopDiscardsChanges
    Note over VM: la corrida sigue hasta el proximo punto de control
    VM->>VM: StopsForCancelAsync en el punto de control
    VM->>PH: CloseAsync(fase en curso, CANCELADA, CANCELADO_POR_ANALISTA, motivo)
    PH->>DB: PhaseExecution CANCELADA con su avance
    alt Cancelar y deshacer
        VM->>DS: DiscardAsync(lote, ejecucion, codigo, carpeta de descartados)
        DS->>DB: BatchRecipient PdfStatus = DESCARTADO
    else Detener aqui
        Note over VM: no toca archivos ni llama al descarte
    end
    VM->>BS: CloseExecutionAsync(ejecucion, CANCELADO_POR_ANALISTA)
    BS->>DB: BatchExecution y Batch a CANCELADO_POR_ANALISTA
    alt la base no respondio
        VM-->>A: aviso con el motivo, el lote no quedo cancelado
    else guardado
        VM-->>A: aviso de lote descartado y pantalla lista para otra corrida
    end
```

- Puntos de control (siempre **entre** pasos, nunca dentro de la escritura de la PLANILLA, de un PDF ni de un
  correo): antes de escribir
  (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:284`), entre el cálculo y la
  escritura y tras el reemplazo (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:58,123,175`), entre dos PDFs
  (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:73`) y entre dos correos
  (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunEmail.cs:265-283`).
- «Cancelar y deshacer» descarta archivos y restaura la PLANILLA; «Detener aquí» no borra, no mueve y deja los
  correos enviados como `ENVIADO` (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Stops.cs:9-18,100-127`;
  `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Cancel.cs:161-177`).
- La cancelación se atiende una sola vez (`_cancelHonoured`), incluso si el paso en curso termina con error o si
  ya no quedaban puntos de control (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Cancel.cs:146-153,195-203`;
  `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:149-161,173-177`).
- Cerrar el modal sin confirmar no cambia nada
  (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Cancel.cs:71-82`).
- Fijado por `tests/FonPrebel.Tests/Presentation/ExecutionCancelTests.cs:31,78,159,190,232`.

## 5. Recuperación tras una interrupción (detectar, validar, cancelar)

```mermaid
sequenceDiagram
    autonumber
    actor A as Analista
    participant VM as ExecutionViewModel
    participant RD as ExecutionStateReader
    participant Q as BatchStateQuery
    participant IE as InterruptedExecutionService
    participant RS as BatchResumeService
    participant FP as InputFingerprintService
    participant DB as FonPrebel.db
    A->>VM: abre la pantalla Ejecucion
    VM->>RD: LoadAsync
    RD->>Q: GetActiveBatchAsync
    Q->>DB: lote mas reciente no terminal
    RD->>IE: Detect(lote activo)
    IE-->>RD: InterruptedExecution o nulo
    RD->>Q: FindResumableAsync
    RD-->>VM: lote activo, reanudable e interrumpida
    VM-->>A: tarjeta con Reanudar y Cancelar
    alt REANUDAR
        VM->>RS: ValidateAsync
        RS->>DB: SetStateAsync(VALIDANDO_RECUPERACION)
        RS->>FP: VerifyAsync(ejecucion)
        FP->>DB: lee las huellas y recalcula SHA-256
        alt todas coinciden y hay al menos una
            RS->>DB: SetStateAsync(LISTO_PARA_REANUDAR)
            RS-->>VM: Succeeded y lista de comparaciones
        else alguna modificada o no disponible, o sin huellas
            RS->>DB: SetStateAsync(PAUSADO_POR_INCONSISTENCIA) sin token
            RS-->>VM: PausedByInconsistency y motivo
        end
    else CANCELAR
        VM->>IE: CancelAsync(interrumpida)
        IE->>DB: fase donde se detuvo a CANCELADA
        IE->>DB: BatchExecution y Batch a CANCELADO_POR_ANALISTA
        VM->>VM: descarta archivos y restaura la PLANILLA (flujo 6)
    end
```

- La detección no escribe nada: se decide sobre el estado ya leído más el registro en memoria de corridas vivas
  (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionStateReader.cs:36-51`;
  `src/FonPrebel/Application/Services/InterruptedExecutionService.cs:63-92`).
- Sólo cuenta la **última** ejecución del lote y nunca un lote terminal
  (`src/FonPrebel/Infrastructure/Database/BatchStateQuery.cs:119-145`).
- La validación no reanuda ni reescribe el archivo del analista: deja el estado y devuelve el motivo por archivo
  (`src/FonPrebel/Application/Services/BatchResumeService.cs:8-22,49-141`).
- **Reintento**: la validación es idempotente y se puede repetir; mientras las huellas no coincidan el lote queda
  pausado y no avanza (`tests/FonPrebel.Tests/Batches/BatchResumeTests.cs:42,76,98,170`).
- **Tras `LISTO_PARA_REANUDAR` la aplicación no continúa el proceso**: la pantalla sólo valida y muestra el
  resultado; la continuación se anuncia como pendiente
  (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Actions.cs:44-52`;
  `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Load.cs:74-77`; ver hallazgo 6 en [states](states.md#findings)).
- Cancelar la corrida interrumpida cierra como `CANCELADA` la fase donde se detuvo —o la primera no completada,
  con motivo distinto según haya empezado o no— y luego descarta
  (`src/FonPrebel/Application/Services/InterruptedExecutionService.cs:95-141,171-194`;
  `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Recovery.cs:73-134`).
- Fijado por `tests/FonPrebel.Tests/Presentation/StaleExecutionTests.cs:34,77,149,217,250,303` y
  `tests/FonPrebel.Tests/Batches/BatchRecoveryRegressionTests.cs:22,61,95,245,266`.

## 6. Descartar la corrida cancelada

```mermaid
sequenceDiagram
    autonumber
    participant VM as ExecutionViewModel
    participant DS as BatchDiscardService
    participant RC as BatchRecipientService
    participant Q as BatchStateQuery
    participant FS as Sistema de archivos
    VM->>DS: DiscardAsync(lote, ejecucion, codigo, carpeta)
    DS->>RC: ListAsync(lote)
    loop cada destinatario con PDF descartable
        DS->>FS: File.Move(PdfPath, carpeta/codigo/nombre)
        DS->>RC: UpdatePdfStatusAsync(DESCARTADO, ruta nueva)
    end
    DS->>Q: FindPlanillaRestoreAsync(ejecucion)
    Q-->>DS: PlanillaPath y PlanillaBackupPath
    alt sin punto de restauracion
        DS-->>VM: NothingToRestore
    else con respaldo
        DS->>FS: copia la PLANILLA escrita como evidencia
        DS->>FS: File.Copy(respaldo, PLANILLA, overwrite)
        DS-->>VM: Restored o Failed y la lista de problemas
    end
    VM->>VM: registra en bitacora y avisa lo que quedo pendiente
```

- La carpeta destino es la configurada o, si está vacía, `Descartados` dentro de la carpeta de salida y, si
  tampoco hay, dentro de la carpeta local de la aplicación
  (`src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs:14-38`;
  `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Discard.cs:85-91`); cada lote usa una
  subcarpeta con su código (`src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs:32-38`).
- **Idempotencia**: un archivo que ya está en la carpeta de descartados no se mueve sobre sí mismo, y un
  jubilado ya `DESCARTADO` no se vuelve a tocar
  (`src/FonPrebel/Application/Services/BatchDiscardService.cs:143-150,282-285`).
- **Sin borrado**: el respaldo se copia encima del original y se queda donde estaba; la evidencia es una copia de
  la PLANILLA escrita con fecha y hora en el nombre (`src/FonPrebel/Application/Services/BatchDiscardService.cs:230-276`;
  `:217-218`).
- **Fallo parcial**: ningún fallo de archivo se convierte en éxito ni lanza excepción al flujo; cada problema
  vuelve en `BatchDiscardResult.Problems` y la restauración se intenta igual
  (`src/FonPrebel/Application/Services/BatchDiscardService.cs:55-79,162-174,201-227`). No hay reintento
  automático; el catálogo de avisos está en [errors](../../operations/errors.md).
- **Sin escritura previa de la PLANILLA** no hay respaldo y se informa `NothingToRestore`
  (`src/FonPrebel/Application/Services/BatchDiscardService.cs:187-195`).
- En la cancelación de una corrida interrumpida el descarte corre **después** de que la cancelación se guardó:
  si no se guardó, no se mueve nada
  (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Recovery.cs:90-98`).
- Fijado por `tests/FonPrebel.Tests/Presentation/InterruptedCancelRestoreTests.cs:32` y
  `tests/FonPrebel.Tests/Configuration/DiscardedFolderPolicyTests.cs:15,26,37,51`.

## Pruebas que fijan estos flujos

| Prueba | Qué fija |
|---|---|
| `tests/FonPrebel.Tests/Presentation/ExecutionRunBatchTests.cs:31,74` | Un lote por corrida, con su código, su arranque y las dos huellas; una corrida nueva no reusa el lote anterior |
| `tests/FonPrebel.Tests/Batches/PhaseExecutionStoreTests.cs:59,102,138` | Cierre repetido sin cambio de horas; un fallo no se convierte en éxito; motivo recortado |
| `tests/FonPrebel.Tests/Batches/BatchResumeTests.cs:15,42,76,98,126,155` | Validación con huellas coincidentes, modificadas, faltantes o ausentes; reanudación rechazada hasta validar |
| `tests/FonPrebel.Tests/Batches/BatchRecoveryRegressionTests.cs:61,151,180,209` | La ejecución reanudada hereda huellas; un envío confirmado no se reofrece ni vuelve a pendiente; código duplicado no crea fila |
| `tests/FonPrebel.Tests/Presentation/ExecutionCancelTests.cs:159,190` | Cancelar durante la escritura no la interrumpe; un lote cancelado por el analista no se ofrece para reanudar |
| `tests/FonPrebel.Tests/Presentation/StaleExecutionTests.cs:34,250` | Un lote en `EJECUTANDO` sin proceso vivo ofrece las dos salidas; una corrida viva en la sesión no se confunde con interrumpida |
| `tests/FonPrebel.Tests/Presentation/InterruptedCancelRestoreTests.cs:32` | Cancelar una corrida interrumpida devuelve la PLANILLA y descarta sus PDFs |

## Open questions

- Política de reintento y espera máxima para los pasos que fallan por un archivo ocupado o por la sesión de
  Outlook: el código la deja en el servicio de correo (`Specs/especificacion-fon-prebel.md:2165-2177`) y no hay
  valores para el resto — `TBD (owner: TBD)`.
- Continuación efectiva de un lote `LISTO_PARA_REANUDAR` (bloque pendiente en la pantalla,
  `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunContext.cs:256-262`) — `TBD (owner: TBD)`.
- Política de reintento del descarte cuando queda algún pendiente
  (`src/FonPrebel/Application/Interfaces/IBatchDiscardService.cs:53-61`) — `TBD (owner: TBD)`.
