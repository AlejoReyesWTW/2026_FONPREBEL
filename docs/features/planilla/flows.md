---
title: Feature — planilla — flujos
owner: TBD
sources:
  - src/FonPrebel/Presentation/ViewModels/Execution/**
  - src/FonPrebel/Application/Services/Planilla*.cs
  - src/FonPrebel/Application/Services/AmountText.cs
  - src/FonPrebel/Application/Services/PdfReport*.cs
  - src/FonPrebel/Application/Services/InputFingerprintService.cs
  - src/FonPrebel/Application/Services/FileFingerprintReader.cs
  - src/FonPrebel/Application/Services/BatchDiscardService.cs
  - src/FonPrebel/Application/Services/BatchRecipientService.cs
  - src/FonPrebel/Application/Services/PhaseExecutionService.cs
  - src/FonPrebel/Application/Validation/ExcelColumnMap.cs
  - src/FonPrebel/Infrastructure/Excel/**
  - src/FonPrebel/Infrastructure/Pdf/**
  - src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs
  - src/FonPrebel/Infrastructure/Database/InputFingerprintStore.cs
  - src/FonPrebel/Infrastructure/Database/BatchStateQuery.cs
  - src/FonPrebel/Application/Execution/**
  - src/FonPrebel/Application/Interfaces/**
  - src/FonPrebel/Domain/ValueObjects/InputFileRole.cs
  - src/FonPrebel/Domain/Enums/PdfStatus.cs
  - tests/FonPrebel.Tests/Excel/**
  - tests/FonPrebel.Tests/Pdf/**
  - tests/FonPrebel.Tests/Presentation/**
verified: 07804d0
status: current
---

# Flujos — planilla

Secuencias de los flujos críticos de la capacidad, con sus caminos de fallo. Los estados que producen se describen en [estados](states.md); los datos, en [datos](data.md). Los códigos y mensajes de error de la aplicación se catalogan en [errores](../../operations/errors.md).

## 1. Lectura y validación de los insumos (fase 1)

```mermaid
sequenceDiagram
    autonumber
    actor A as Analista
    participant VM as ExecutionViewModel
    participant P as StartReadinessProbe
    participant CFG as AppConfiguration
    participant RD as OpenXmlWorkbookReader
    participant REC as RunBatchRecorder
    participant FP as InputFingerprintService
    participant DB as SQLite (lotes)
    A->>VM: INICIAR
    VM->>CFG: lee las 4 claves del proceso
    alt falta alguna ruta u hoja
        VM-->>A: no hay nada que leer y no arranca
    else configuración completa
        VM->>P: Inspect(rutas, hoja de la PLANILLA)
    P->>P: prueba de escritura de ambos insumos
    alt un insumo está tomado
        VM-->>A: play inactivo con el archivo a cerrar
        VM-->>A: no lee ni escribe nada
    else libros libres
        P->>P: PlanillaPolicyCells.CountFilled
        P-->>VM: filas de póliza con importe (aviso)
        VM->>RD: ReadSheet(BASE, hoja de la BASE)
        VM->>RD: ReadSheet(PLANILLA, hoja de la PLANILLA)
        alt el libro o la hoja no se puede leer
            VM-->>A: fase 1 falla con el motivo, sin escribir
        else ambas hojas leídas
            VM->>REC: OpenAsync(BASE, PLANILLA, filas)
            REC->>DB: crea lote, ejecución y fase 1
            REC->>FP: CaptureAsync(Consolidated, AnalystFile)
            FP->>DB: guarda una huella por papel
            alt huella no disponible o papel desconocido
                FP-->>REC: InputNotAvailable / InvalidData
                REC-->>VM: motivo; la fase 1 falla y la corrida se detiene
            else huellas registradas
                VM->>VM: CanOpenForWriting(PLANILLA)
                alt la PLANILLA está abierta en otro programa
                    VM->>DB: fase 1 FALLIDA, código ARCHIVO_ABIERTO
                    VM-->>A: hay que cerrar la PLANILLA; no se escribió nada
                else la PLANILLA se puede escribir
                    VM->>DB: fase 1 COMPLETADA con filas
                    VM->>VM: punto de control de pausa y cancelación
                    VM->>VM: sigue con la fase 2
                end
            end
        end
    end
    end
```

Evidencia: lectura de las claves y salida temprana (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunContext.cs:45-58`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:114-120`); comprobación previa (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:129-135`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.StartChecks.cs:64-90`; `src/FonPrebel/Infrastructure/Excel/StartReadinessProbe.cs:29-45`), que lee los dos libros sin abrirlos para escribir y cuenta las filas de póliza con `PlanillaPolicyCells.CountFilled` (`src/FonPrebel/Infrastructure/Excel/StartReadinessProbe.cs:68`), además de dejar la incongruencia en la bitácora cuando el conteo cambia (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.StartChecks.cs:136-154`); lectura de hojas y fallo (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:196-231`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunBatch.cs:285-313`); apertura del lote con huellas y fase 1 (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:99-151`; fallo del lote en `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunBatch.cs:40-68`); huellas y sus fallos (`src/FonPrebel/Application/Services/InputFingerprintService.cs:43-117`; `src/FonPrebel/Infrastructure/Database/InputFingerprintStore.cs:30-97`); archivo tomado (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:251-267`); cierre de la fase 1 (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:271-287`).

Fallos parciales, reintentos e idempotencia:

- **Sin lote no hay corrida**: si el lote, la ejecución o las huellas no se pueden registrar, la fase 1 se detiene antes de escribir (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunBatch.cs:53-63`). Sin los tres servicios de registro la pantalla lee y escribe igual y no guarda nada (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunBatch.cs:44-46`).
- **La comprobación previa se repite justo antes de abrir los archivos** (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:127-135`).
- **La sonda de escritura no lee, no copia y no reintenta**: abre con `FileShare.None` y cierra; si el archivo no existe, cuenta como disponible (`src/FonPrebel/Infrastructure/Excel/WorkbookWriteAvailability.cs:21-46`).
- **Una huella no verificable nunca cuenta como coincidencia** (`src/FonPrebel/Application/Services/InputFingerprintService.cs:152-172`), y registrar un papel existente lo reemplaza en lugar de duplicarlo (`src/FonPrebel/Infrastructure/Database/InputFingerprintStore.cs:55-79`).

## 2. Cálculo y llenado de la PLANILLA (fase 2)

```mermaid
sequenceDiagram
    autonumber
    participant VM as ExecutionViewModel
    participant CAL as PlanillaFillCalculator
    participant MAP as ExcelColumnMap
    participant AMT as AmountText
    participant DLG as ConfirmationDialog
    participant WR as OpenXmlWorkbookWriter
    participant DB as SQLite (lote y fases)
    VM->>CAL: Build(BASE, PLANILLA)
    CAL->>MAP: Resolve encabezados de BASE y PLANILLA
    alt faltan columnas obligatorias
        CAL-->>VM: plan bloqueado con motivos
        VM->>DB: fase 2 FALLIDA, código COLUMNAS
        VM-->>VM: no escribe nada
    else columnas completas
        CAL->>CAL: indexa BASE por cédula y póliza
        CAL->>CAL: agrupa filas seguidas de la PLANILLA
        CAL->>AMT: interpreta y compara importes
        CAL-->>VM: cuotas, totales, combinaciones, grupos sin tocar
        VM->>DB: abre la fase 2 con los grupos
        VM->>VM: registra cruce e incongruencias en la bitácora
        VM->>VM: punto de control de cancelación
        alt no hay nada que escribir y hay grupos sin completar
            VM->>DB: fase 2 FALLIDA, código SIN_COMPLETAR
            VM-->>VM: no escribe nada
        else no hay nada que escribir y ningún grupo sin completar
            VM->>DB: fase 2 COMPLETADA con cero
        else hay trabajo
            VM->>DLG: confirmar escritura (ruta y conteos)
            alt el analista dice que no
                VM->>DB: fase 2 CANCELADA, ESCRITURA_NO_CONFIRMADA
                VM-->>VM: no toca el archivo
            else confirma
                VM->>VM: punto de control de cancelación
                VM->>WR: Apply(PLANILLA, hoja, plan)
                alt el escritor rechaza (respaldo, verificación o reemplazo)
                    WR-->>VM: WorkbookWriteException
                    VM->>DB: fase 2 FALLIDA, ESCRITURA_RECHAZADA
                    VM-->>VM: aviso con el archivo y el motivo; original intacto
                else escritura verificada y reemplazada
                    VM->>DB: guarda el punto de restauración
                    VM->>VM: registra el paso en la bitácora
                    VM->>VM: punto de control de cancelación y pausa
                    VM->>DB: fase 2 COMPLETADA con grupos completados
                    VM->>VM: pasa a la fase 3
                end
            end
        end
    end
```

Evidencia: construcción del plan (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:40-45`; `src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:46-113`); resolución de columnas y bloqueo (`src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:51-75`); índice de la BASE con cédula arrastrada y fila de póliza por número (`src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:115-150,197-198`); agrupación por filas seguidas de la misma cédula y póliza (`src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:98-110`); decisión por grupo (`src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:218-333`): grupo no encontrado en la BASE o con fórmula como texto o con distinto número de filas queda intacto (`:228-249`), conflicto de importe o de total deja el grupo entero sin tocar (`:271-313`), el cero de una fila de póliza cuenta como vacío y se completa (`:194-195,271-279`), y un grupo escrito lleva cuota, total como fórmula y combinación (`:315-331`); cierre de subprocesos y fase 2 (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:44-95`); confirmación al analista (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunContext.cs:23-36`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:102-119`); rechazo del escritor (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:132-152`; `src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriter.cs:40-82`); punto de restauración y cierre (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:159-195`).

Fallos parciales, reintentos e idempotencia:

- **La aplicación nunca agrega filas**: procesa sólo las filas de póliza de la PLANILLA, y si a la PLANILLA le faltan filas respecto de la BASE no agrega nada (`src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:1-30,152-185`).
- **Un grupo incongruente se aísla**: no entra al plan, se informa con su fila, cédula, póliza y motivo (`src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:345-351`; `src/FonPrebel/Application/Interfaces/IPlanillaFillCalculator.cs:42-49`), y los demás grupos se escriben igual (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:74-101`; probado en `tests/FonPrebel.Tests/Excel/PlanillaPartialWriteTests.cs:52`).
- **Un valor igual no se reescribe; uno distinto no se sobrescribe** (`src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:267-276`; `tests/FonPrebel.Tests/Excel/PlanillaFillCalculatorTests.cs:132,147`).
- **El cero de una fila de concepto no se toca**, y el de la BASE es un valor válido (`src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:194-195`; `tests/FonPrebel.Tests/Excel/PlanillaZeroAndGroupTests.cs:67,85`).
- **La suma es decimal exacta y la tolerancia de comparación es una millonésima** (`src/FonPrebel/Application/Services/AmountText.cs:41,89-92`; `tests/FonPrebel.Tests/Excel/PlanillaFillCalculatorTests.cs:178`).
- **Los puntos de control de pausa y cancelación están fuera de la escritura**: se consultan antes de confirmar, antes de escribir y después del reemplazo, nunca a medio reemplazar (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:58,123,175,181`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunContext.cs:285-313`).

## 3. Respaldo, reemplazo atómico y punto de restauración

```mermaid
sequenceDiagram
    autonumber
    participant VM as ExecutionViewModel
    participant WR as OpenXmlWorkbookWriter
    participant BK as WorkbookBackup
    participant TMP as AtomicFileReplacement
    participant ED as OpenXmlWorkbookSheetEditor
    participant VF as OpenXmlWorkbookWriteVerifier
    participant DB as SQLite (BatchExecution)
    participant DS as BatchDiscardService
    VM->>WR: Apply(ruta, hoja, plan)
    WR->>WR: ValidatePlan (columnas del plan)
    WR->>BK: Create(ruta)
    BK->>BK: copia a Respaldo y compara tamaño y SHA-256
    alt el respaldo no se puede crear o no coincide
        BK-->>WR: WorkbookBackupException
        WR-->>VM: nada se escribió; original intacto
    else respaldo verificado
        WR->>TMP: recoge temporales sobrantes y nombra el nuevo
        WR->>TMP: copia el original al temporal
        alt el original está abierto en otro programa
            TMP-->>WR: WorkbookWriteException
            WR-->>VM: nada se escribió; original intacto
        else copia hecha
            WR->>ED: ApplyTo(temporal, hoja, plan)
            alt una celda del plan guarda una fórmula como texto
                ED-->>WR: WorkbookWriteException; no se pisa
            else escritura aplicada
                WR->>VF: Verify(temporal, original, hoja, plan)
                alt la verificación no coincide
                    VF-->>WR: fallas detalladas
                    WR-->>VM: WorkbookWriteException; temporal descartado
                else verificación superada
                    WR->>TMP: Replace(temporal, ruta) con hasta 3 intentos
                    TMP-->>WR: original reemplazado en un solo paso
                    WR-->>VM: resultado con respaldo y verificación
                    VM->>DB: guarda PlanillaPath y PlanillaBackupPath
                end
            end
        end
    end
    Note over VM,DS: Al cancelar el lote, el descarte usa ese punto de restauración
    DS->>DB: FindPlanillaRestoreAsync(ejecución)
    alt la ejecución no tiene punto utilizable
        DS-->>DS: NothingToRestore: el original nunca se tocó
    else hay punto y el respaldo existe
        DS->>DS: copia la PLANILLA escrita como evidencia
        DS->>DS: File.Copy(respaldo, PLANILLA, overwrite)
        DS-->>DS: Restored; el respaldo se queda donde estaba
    end
```

Evidencia: contrato y orden de la escritura (`src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriter.cs:40-82`; `src/FonPrebel/Application/Interfaces/IWorkbookWriter.cs:24-29`); validación previa del plan (`src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriter.cs:123-152`); respaldo verificado y nombres libres (`src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs:47-137`); copia al temporal y temporal sobrante (`src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriter.cs:56-61,98-121`; `src/FonPrebel/Infrastructure/Excel/AtomicFileReplacement.cs:92-111`); editor que no pisa fórmulas como texto (`src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookSheetEditor.cs:30-97,281-289`); verificación posterior (`src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriteVerifier.cs:51-76`); reemplazo con 3 intentos de 200 ms y alternativa `File.Move` (`src/FonPrebel/Infrastructure/Excel/AtomicFileReplacement.cs:17-62,118-131`); descarga del temporal en `finally` (`src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriter.cs:78-81`); punto de restauración (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunBatch.cs:177-193`; `src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:224-230`; `src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs:22-60`); lectura y uso del punto al descartar (`src/FonPrebel/Infrastructure/Database/BatchStateQuery.cs:165-184`; `src/FonPrebel/Application/Interfaces/BatchSnapshots.cs:79-83`; `src/FonPrebel/Application/Services/BatchDiscardService.cs:181-229`).

Fallos parciales, reintentos e idempotencia:

- **Nada se escribe hasta que el respaldo está verificado**: misma longitud y mismo SHA-256 que el original (`src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs:89-115`; probado en `tests/FonPrebel.Tests/Excel/WorkbookWriteSafetyTests.cs:37,92`).
- **El original nunca se abre para escribir**: se trabaja sobre un temporal en la misma carpeta y sólo al final se reemplaza (`src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriter.cs:54-76`; `tests/FonPrebel.Tests/Excel/WorkbookWriteSafetyTests.cs:120`).
- **Ante una verificación fallida, el temporal se descarta y el original queda igual** (`src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriter.cs:66-81`).
- **El reemplazo se reintenta 3 veces con 200 ms de pausa** cuando el destino está tomado por un instante (`src/FonPrebel/Infrastructure/Excel/AtomicFileReplacement.cs:17-19,38-62`). El respaldo **no** se pisa si ya existe: agrega un contador (`src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs:120-131`; `tests/FonPrebel.Tests/Excel/WorkbookWriteSafetyTests.cs:69`).
- **El punto de restauración se guarda antes de consultar la cancelación**, para que una cancelación pedida durante la escritura también pueda restaurar (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:164-167`). Si no se puede guardar, queda el aviso en la bitácora y la corrida sigue (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunBatch.cs:187-193`).
- **Al restaurar, primero se guarda la evidencia de la PLANILLA escrita y después se copia el respaldo encima**; el respaldo no se mueve ni se renombra (`src/FonPrebel/Application/Services/BatchDiscardService.cs:199-228`; `tests/FonPrebel.Tests/Presentation/CancelRestoresInputsTests.cs:35,70`). Si la corrida nunca escribió, no hay punto y no hay nada que restaurar (`tests/FonPrebel.Tests/Presentation/CancelRestoresInputsTests.cs:173`).

## 4. Generación y cifrado de los PDFs (fase 3)

```mermaid
sequenceDiagram
    autonumber
    participant VM as ExecutionViewModel
    participant RD as OpenXmlWorkbookReader
    participant DOC as PdfReportDocuments + PdfReportGrouping
    participant REC as BatchRecipientService
    participant FS as PdfReportFiles
    participant PDF as PdfReportBuilder
    participant DB as SQLite (BatchRecipient)
    VM->>VM: punto de control de cancelación
    VM->>VM: lee Output.Folder
    alt no hay carpeta de salida configurada
        VM->>DB: fase 3 CANCELADA, código OMITIDA
        VM-->>VM: la corrida termina bien tras la fase 2
    else hay carpeta
        VM->>RD: relee la hoja escrita de la PLANILLA
        alt la hoja no se puede leer
            VM->>DB: fase 3 FALLIDA, código LECTURA
            VM-->>VM: no genera PDFs
        else hoja releída
            VM->>DOC: From(hoja)
            alt faltan columnas que el PDF muestra
                VM->>DB: fase 3 FALLIDA, código COLUMNAS
            else no hay jubilados en la hoja
                VM->>DB: fase 3 CANCELADA, código OMITIDA
            else hay jubilados
                VM->>DB: abre la fase 3 con el total
                VM->>REC: RegisterAsync(jubilados y sin documento)
                REC->>DB: filas con PdfStatus PENDIENTE
                loop un jubilado con documento
                    VM->>FS: Write(generador, jubilado, período, carpeta)
                    FS->>PDF: Build(documento)
                    PDF->>PDF: dibuja y cifra con la cédula
                    PDF-->>FS: bytes del PDF
                    FS->>FS: File.WriteAllBytes({cédula}.pdf)
                    FS-->>VM: resultado con ruta o motivo
                    VM->>REC: UpdatePdfStatusAsync (GENERADO o FALLIDO)
                    REC->>DB: estado y ruta del PDF
                    VM->>VM: punto de control de cancelación entre PDFs
                end
                VM->>REC: jubilados sin documento como FALLIDO
                alt todos con PDF y sin jubilados sin documento
                    VM->>DB: fase 3 COMPLETADA
                else falta algún PDF o hay jubilados sin documento
                    VM->>DB: fase 3 FALLIDA, código PDF_INCOMPLETO
                end
            end
        end
    end
```

Evidencia: inicio de la fase y omisión sin carpeta (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:61-86`); relectura de la hoja escrita y su fallo (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:88-106,243-258`); armado de documentos, bloqueo y hoja sin jubilados (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:95-116`; `src/FonPrebel/Application/Services/PdfReportDocuments.cs:115-174`); piezas faltantes, falta de lote y carpeta de salida (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:121-151`; `src/FonPrebel/Application/Services/PdfReportFiles.cs:47-54`); registro de jubilados y motivo de los que no tienen documento (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:153-181`; `src/FonPrebel/Application/Services/BatchRecipientService.cs:40-108`); bucle de generación, estado por jubilado y punto de control entre PDFs (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:26-120`); generación y cifrado (`src/FonPrebel/Application/Services/PdfReportFiles.cs:59-89`; `src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:39-104,252-262`); cierre de la fase y código de incompleta (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:185-239`).

Reglas y fallos verificados:

- **El PDF no calcula importes**: toma los seis valores de la hoja escrita y el total de cada grupo que la corrida ya escribió (`src/FonPrebel/Application/Services/PdfReportDocuments.cs:66-82`; `src/FonPrebel/Application/Services/PdfReportGrouping.cs:76-89`; `src/FonPrebel/Application/Interfaces/IPdfReportBuilder.cs:1-16`). Si un grupo no trae total, ese jubilado se queda sin documento y el motivo se informa (`src/FonPrebel/Application/Services/PdfReportGrouping.cs:76-89`; `tests/FonPrebel.Tests/Pdf/PdfReportGroupingTests.cs:102`).
- **Un jubilado con una fila a la que le falta un dato que el PDF muestra no recibe documento**; su motivo va a la bitácora de incongruencias (`src/FonPrebel/Application/Services/PdfReportDocuments.cs:177-232`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:176-181`; `tests/FonPrebel.Tests/Presentation/ExecutionRunPdfTests.cs:72`).
- **El cifrado es de 128 bits** (`PdfDocumentSecurityLevel.Encrypted128Bit`), con contraseña de apertura y de propietario igual a la cédula normalizada sin puntos; permite imprimir y extraer contenido, y no permite modificar ni anotar (`src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:23-30,252-262`; probado en `tests/FonPrebel.Tests/Pdf/PdfReportBuilderTests.cs:30,38`; `tests/FonPrebel.Tests/Presentation/ExecutionRunPdfTests.cs:41`).
- **El archivo se escribe de una sola vez y ya cifrado**: nunca queda un PDF sin contraseña en la carpeta (`src/FonPrebel/Application/Services/PdfReportFiles.cs:76-85`).
- **Un jubilado que falla no detiene a los demás**: el resultado vuelve con su motivo y el siguiente se procesa igual (`src/FonPrebel/Application/Services/PdfReportFiles.cs:87-93`). **No hay reintento** de un PDF fallido dentro de la corrida.
- **El motivo de un fallo nunca incluye la ruta**, porque el nombre del archivo es la cédula y la cédula es la contraseña (`src/FonPrebel/Application/Services/PdfReportFiles.cs:87-102`).
- **El nombre del archivo es `{cédula}.pdf`** con la cédula sin puntos (`src/FonPrebel/Application/Services/PdfReportFiles.cs:38-41`).
- **El período del documento sale del lote**, no de un valor escrito a mano: el año y el mes se toman del período del lote abierto (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:105`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:32-33`), y el título y el mes del PDF se forman con ellos (`src/FonPrebel/Application/Services/PdfReportLayout.cs:96-100`).
- **La cancelación se atiende entre dos PDFs, nunca dentro de la escritura de uno** (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:72-76`; `tests/FonPrebel.Tests/Presentation/ExecutionRunPdfTests.cs:170`).
- **Si la fase se omite o queda incompleta, la corrida no afirma que salió bien**: una fase omitida deja la corrida en pie y una incompleta cierra la fase con `PDF_INCOMPLETO` (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:79-85,109-116,220-232`; `tests/FonPrebel.Tests/Presentation/ExecutionRunPdfTests.cs:106`).
- **El avance de la fase son los PDFs escritos sobre el total de jubilados** (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:53`; `tests/FonPrebel.Tests/Presentation/ExecutionRunPdfTests.cs:143`).

## Open questions

- Qué hacer con los PDFs ya escritos en la carpeta de salida cuando la fase termina `PDF_INCOMPLETO` o cuando la corrida se cancela: hoy el descarte los mueve, pero no hay política para el caso incompleto sin descarte — `TBD (owner: TBD)`.
- Si se debe reintentar la generación de un PDF fallido dentro de la misma corrida: hoy no se reintenta (`src/FonPrebel/Application/Services/PdfReportFiles.cs:87-93`) — `TBD (owner: TBD)`.
- Si un jubilado sin documento (dato faltante) debe quedar `FALLIDO` con su motivo: hoy se marca así (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:103-119`) — `TBD (owner: TBD)`.

## Ver también

[README](README.md) · [Datos](data.md) · [Estados](states.md) · [lotes — flujos](../lotes/flows.md) · [errores](../../operations/errors.md)
