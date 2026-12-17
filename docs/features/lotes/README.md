---
title: Feature lotes — ciclo de vida del lote y ejecución de las fases
owner: TBD
sources:
  - src/FonPrebel/Domain/Entities/Batch.cs
  - src/FonPrebel/Domain/Entities/BatchExecution.cs
  - src/FonPrebel/Domain/Entities/PhaseExecution.cs
  - src/FonPrebel/Domain/Entities/BatchRecipient.cs
  - src/FonPrebel/Domain/Entities/ExecutionInputFingerprint.cs
  - src/FonPrebel/Domain/Enums/**
  - src/FonPrebel/Domain/ValueObjects/**
  - src/FonPrebel/Application/Services/Batch*.cs
  - src/FonPrebel/Application/Services/PhaseExecutionService.cs
  - src/FonPrebel/Application/Services/InputFingerprintService.cs
  - src/FonPrebel/Application/Services/FileFingerprintReader.cs
  - src/FonPrebel/Application/Services/InterruptedExecutionService.cs
  - src/FonPrebel/Application/Services/LiveRunRegistry.cs
  - src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs
  - src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs
  - src/FonPrebel/Application/Execution/**
  - src/FonPrebel/Application/Interfaces/Batch*.cs
  - src/FonPrebel/Application/Interfaces/IBatch*.cs
  - src/FonPrebel/Application/Interfaces/IPhaseExecution*.cs
  - src/FonPrebel/Application/Interfaces/IInputFingerprint*.cs
  - src/FonPrebel/Application/Interfaces/IInterruptedExecutionService.cs
  - src/FonPrebel/Application/Interfaces/ILiveRunRegistry.cs
  - src/FonPrebel/Infrastructure/Database/AppDbContext.cs
  - src/FonPrebel/Infrastructure/Database/Batch*.cs
  - src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs
  - src/FonPrebel/Infrastructure/Database/InputFingerprintStore.cs
  - src/FonPrebel/Presentation/ViewModels/ExecutionViewModel.cs
  - src/FonPrebel/Presentation/ViewModels/HistoryViewModel.cs
  - src/FonPrebel/Presentation/ViewModels/MetricsViewModel.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/**
verified: 07804d0
status: current
---

# Feature `lotes` — ciclo de vida del lote y ejecución de las fases

## Qué hace

Agrupa el trabajo mensual en **lotes** y gobierna su ciclo de vida y el de sus fases: crear el lote con su
ejecución 1 y las cinco fases en `PENDIENTE` (`src/FonPrebel/Application/Services/BatchService.cs:262-286`;
`src/FonPrebel/Domain/ValueObjects/PhaseCatalog.cs:19-22`), arrancarlo y cerrarlo, registrar las huellas
`SHA-256` de los insumos para poder reanudar con seguridad (`src/FonPrebel/Application/Services/InputFingerprintService.cs:8-21`),
llevar el estado y las horas de cada fase (`src/FonPrebel/Application/Services/PhaseExecutionService.cs:7-19`),
guardar el resultado por jubilado —estado del PDF y del envío— (`src/FonPrebel/Domain/Entities/BatchRecipient.cs:1-50`),
detectar una corrida que quedó en `EJECUTANDO` sin proceso vivo (`src/FonPrebel/Application/Services/InterruptedExecutionService.cs:63-92`),
y descartar una corrida cancelada moviendo PDFs y restaurando la PLANILLA
(`src/FonPrebel/Application/Services/BatchDiscardService.cs:10-30`). Reanudar **nunca** crea un lote nuevo
(`Specs/especificacion-fon-prebel.md:422`).

## Quién la usa

| Actor | Cómo la usa |
|---|---|
| Analista | Pantalla **Ejecución**: pulsa INICIAR, confirmar escritura, CANCELAR / «Detener aquí», REANUDAR y CANCELAR de una corrida interrumpida (`src/FonPrebel/Presentation/ViewModels/ExecutionViewModel.cs:187-195`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Cancel.cs:71-98`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Stops.cs:100-127`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Actions.cs:53-107`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Recovery.cs:73-134`) |
| Pantalla **Métricas** | Lee lotes y destinatarios por lotes del alcance (`src/FonPrebel/Presentation/ViewModels/MetricsViewModel.cs:161-173`) |
| Pantalla **Historial y reportes** | Consulta la página de lotes con `IBatchHistoryQuery` (`src/Fonprebel/Presentation/ViewModels/HistoryViewModel.cs:1-264`) y ofrece las dos únicas acciones de escritura de la sección (S121): descargar el informe del lote con `INotificationReportService` —o reutilizarlo si ya está escrito— y abrir su carpeta con `IFolderOpener` (`src/Fonprebel/Presentation/ViewModels/History/HistoryReportActions.cs:34-96`; `src/Fonprebel/Infrastructure/FileStorage/FolderOpener.cs:1-56`), y cerrar como `CANCELADO_POR_ANALISTA` un lote con la corrida abierta con `IBatchService.CloseExecutionAsync`, sin borrar ni mover la PLANILLA ni los PDFs (`src/Fonprebel/Presentation/ViewModels/History/HistoryReportActions.cs:98-169`) |

## Casos de uso

- Iniciar una corrida: crear el lote, arrancarlo, huellizar los dos insumos y abrir la fase 1 (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:99-154`).
- Registrar el avance de cada fase con su hora de inicio y su hora de fin (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:157-190`).
- Registrar o actualizar el PDF y el envío de cada jubilado del lote (`src/FonPrebel/Application/Interfaces/IBatchRecipientService.cs:15-62`).
- Validar una reanudación comparando huellas antes de dejar el lote `LISTO_PARA_REANUDAR` (`src/FonPrebel/Application/Interfaces/IBatchResumeService.cs:5-28`).
- Cancelar la corrida viva o una interrumpida y descartar el lote (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Cancel.cs:146-189`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Recovery.cs:73-134`).

## Componentes (C4 nivel 3)

```mermaid
flowchart TB
    subgraph ui["Presentación — pantalla Ejecución"]
        vm["ExecutionViewModel<br/>parciales Run/Cancel/Recovery/Discard"]
        rec["RunBatchRecorder"]
        reader["ExecutionStateReader"]
    end
    subgraph svc["Servicios de aplicación"]
        bs["BatchService"]
        brs["BatchResumeService"]
        bds["BatchDiscardService"]
        brc["BatchRecipientService<br/>+ RecipientProcessingPolicy"]
        pes["PhaseExecutionService"]
        ifs["InputFingerprintService"]
        ies["InterruptedExecutionService<br/>+ LiveRunRegistry"]
    end
    subgraph persist["Persistencia EF Core"]
        bstore["BatchStore"]
        bquery["BatchStateQuery"]
        pstore["PhaseExecutionStore"]
        rstore["BatchRecipientStore"]
        fstore["InputFingerprintStore"]
    end
    subgraph dom["Dominio"]
        ent["Entidades del lote"]
        cat["PhaseCatalog · SubprocessCatalog"]
        enums["Enums de estado"]
    end
    sqldb[("FonPrebel.db<br/>SQLite")]
    vm --> rec
    vm --> reader
    rec --> bs
    rec --> ifs
    rec --> pes
    reader --> bquery
    reader --> brs
    reader --> ies
    brs --> bs
    brs --> ifs
    vm --> brc
    vm --> bds
    bds --> brc
    bs --> bstore
    pes --> pstore
    brc --> rstore
    ifs --> fstore
    bstore --> sqldb
    bquery --> sqldb
    pstore --> sqldb
    rstore --> sqldb
    fstore --> sqldb
    bs -.-> ent
    pes -.-> cat
    bs -.-> enums
```

| Componente | Responsabilidad | Código |
|---|---|---|
| `ExecutionViewModel` (parciales) | Pantalla Ejecución: corre las fases 1 a 3, pide confirmación de escritura, atiende «Cancelar y deshacer» / «Detener aquí» y la cancelación de una corrida interrumpida | `src/FonPrebel/Presentation/ViewModels/ExecutionViewModel.cs:36-167`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:93-184`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:30-198`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:61-240`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Cancel.cs:146-189`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Stops.cs:100-127`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Recovery.cs:73-134`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Discard.cs:38-140` |
| `RunBatchRecorder` | Abre el lote de la corrida, inicia la ejecución, captura las huellas, arranca y cierra la fila de cada fase y cierra el lote | `src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:22-256` |
| `ExecutionStateReader` | Lee el lote activo, el lote reanudable y la corrida interrumpida; ejecuta la validación de recuperación y relee el estado | `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionStateReader.cs:14-70` |
| `BatchService` (`IBatchService`) | Ciclo de vida del lote y de sus ejecuciones: crear, iniciar, reanudar, cerrar, cambiar estado, guardar el punto de restauración de la PLANILLA | `src/FonPrebel/Application/Services/BatchService.cs:18-286` |
| `BatchResumeService` (`IBatchResumeService`) | Validación de recuperación en el orden del diseño: buscar ejecución recuperable, pasar a `VALIDANDO_RECUPERACION`, comparar huellas y dejar `LISTO_PARA_REANUDAR` o `PAUSADO_POR_INCONSISTENCIA`. No reanuda | `src/FonPrebel/Application/Services/BatchResumeService.cs:24-210` |
| `BatchDiscardService` (`IBatchDiscardService`) | Descarte de la corrida cancelada: mueve PDFs a descartados, marca `DESCARTADO`, guarda la evidencia de la PLANILLA y la restaura desde el respaldo de esa corrida | `src/FonPrebel/Application/Services/BatchDiscardService.cs:31-316` |
| `BatchRecipientService` + `RecipientProcessingPolicy` | Registro de jubilados con cédula normalizada y clave única `(BatchId, Cedula)`; actualiza estado de PDF y de envío; responde qué es reenviable o regenerable | `src/FonPrebel/Application/Services/BatchRecipientService.cs:19-238`; `src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:20-62` |
| `PhaseExecutionService` (`IPhaseExecutionService`) | Valida y registra estado, horas, avance y motivo de error de cada fase; recorta código a 40 y motivo a 1000 caracteres | `src/FonPrebel/Application/Services/PhaseExecutionService.cs:16-119`; `src/FonPrebel/Application/Interfaces/IPhaseExecutionService.cs:22-23` |
| `InputFingerprintService` + `FileFingerprintReader` | Captura y compara la huella `SHA-256` (contenido, tamaño y fecha) de los archivos de entrada de una ejecución | `src/FonPrebel/Application/Services/InputFingerprintService.cs:22-209`; `src/FonPrebel/Application/Services/FileFingerprintReader.cs:15-70` |
| `InterruptedExecutionService` + `LiveRunRegistry` | Detecta la ejecución que quedó en `EJECUTANDO` sin proceso vivo y la cancela; registro en memoria de las corridas vivas de la sesión | `src/FonPrebel/Application/Services/InterruptedExecutionService.cs:25-194`; `src/FonPrebel/Application/Services/LiveRunRegistry.cs:14-45` |
| `BatchStore` / `BatchStateQuery` | Persistencia y consulta de lotes, ejecuciones y auditoría de la ejecución: un contexto por operación, transiciones atómicas | `src/FonPrebel/Infrastructure/Database/BatchStore.cs:16-354`; `src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs:15-67`; `src/FonPrebel/Infrastructure/Database/BatchStateQuery.cs:13-237` |
| `PhaseExecutionStore` / `BatchRecipientStore` / `InputFingerprintStore` | Persistencia de fases, destinatarios y huellas | `src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:24-178`; `src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:14-272`; `src/FonPrebel/Infrastructure/Database/InputFingerprintStore.cs:13-131` |
| `BatchCodeGenerator` | Único lugar que conoce el formato del identificador de lote (provisional `AAAA-MM-NNN`, `2026-11-002`) | `src/FonPrebel/Application/Services/BatchCodeGenerator.cs:16-114` |
| `BatchStatusRules` | Qué estados son terminales, recuperables o descartados | `src/FonPrebel/Application/Interfaces/BatchStatusRules.cs:9-35` |
| `PhaseCatalog` / `SubprocessCatalog` / `PhaseSubprocess` | Fijan las cinco fases y los 25 subprocesos (5/8/5/4/3) con su rótulo en español | `src/FonPrebel/Domain/ValueObjects/PhaseCatalog.cs:10-23`; `src/FonPrebel/Application/Execution/SubprocessCatalog.cs:11-62`; `src/FonPrebel/Application/Execution/PhaseSubprocess.cs:12-53` |

Registro de dependencias: `AddFonPrebelBatches` (`src/FonPrebel/Infrastructure/Database/BatchServiceCollectionExtensions.cs:18-48`).

## Dependencias externas

- **Base local SQLite** (`FonPrebel.db`): única fuente de verdad del estado; 5 tablas propias (ver [data](data.md)) más `EmailConfiguration` y `AppConfiguration`, que pertenecen a otras features/áreas (`src/FonPrebel/Infrastructure/Database/AppDbContext.cs:18-30`).
- **Sistema de archivos**: mueve PDFs a la carpeta de descartados y copia el respaldo sobre la PLANILLA (`src/FonPrebel/Application/Services/BatchDiscardService.cs:154-158,218`); la ruta de descartados se resuelve con `DiscardedFolderPolicy.Resolve` (`src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs:22-25`).
- **Configuración de la aplicación** (`AppConfiguration`): claves `Inputs.ConsolidadoPath`, `Inputs.PlanillaPath`, `Output.Folder`, `Output.DiscardedFolder`; valores y validaciones en [config](../../operations/config.md).
- **Excel, PDF y correo**: la fase 2 escribe la PLANILLA, la fase 3 genera los PDFs y la fase 4 los envía; esos pasos son de las features [planilla](../planilla/README.md) y [correo](../correo/README.md).
- **Bitácoras** (Serilog): cada paso de la corrida, el cierre de cada fase y el descarte se escriben en `ejecucion.log` con el código del lote (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunBatch.cs:232-249`); catálogo en [errors](../../operations/errors.md).

## Depende de / lo usan

- **Usa**: `AppConfiguration` para rutas y carpeta de descartados (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Discard.cs:85-104`); el lector/escritor de Excel, el generador de PDFs y `IEmailSendingService` para las fases 2, 3 y 4 (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:132`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:42-44`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunEmail.cs:124-130`).
- **Lo usan**: pantalla Ejecución como orquestador de la corrida (`src/FonPrebel/Presentation/ViewModels/ExecutionViewModel.cs:113-167`); pantalla Métricas para leer lotes y destinatarios (`src/FonPrebel/Presentation/ViewModels/MetricsViewModel.cs:53,161-173`); la feature [correo](../correo/README.md) escribe el estado de envío de `BatchRecipient` a través de `IBatchRecipientService` (`src/FonPrebel/Application/Services/EmailSendingService.cs:221-238,304-327`).

## Ver también

[Data](data.md) · [Estados](states.md) · [Flujos](flows.md) ·
[Contenedores](../../architecture/c4-containers.md) · [Configuración](../../operations/config.md) ·
[Errores y bitácoras](../../operations/errors.md) · [Clasificación de datos](../../security/data-classification.md) ·
[Feature planilla](../planilla/README.md) · [Feature correo](../correo/README.md)

## Open questions

- Formato definitivo del identificador de lote (`Batch.Code`): hoy se usa el ejemplo del spec `2026-11-002` como
  patrón provisional `AAAA-MM-NNN` y se avisa una vez en el log (`src/FonPrebel/Application/Services/BatchCodeGenerator.cs:8-14,100-113`;
  `Specs/especificacion-fon-prebel.md:416-418`) — `TBD (owner: TBD)`.
- Política de reintentos para envíos `FALLIDO` e `INCIERTO` y contador `SendAttemptCount`
  (`src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:15-18`; `Specs/especificacion-fon-prebel.md:2165-2177`) — `TBD (owner: TBD)`.
- Fórmula del progreso general de la corrida, que la pantalla no calcula (`src/FonPrebel/Presentation/ViewModels/ExecutionViewModel.cs:28-29`;
  `Specs/especificacion-fon-prebel.md:2219-2233`) — `TBD (owner: TBD)`.
- Papel `PolicySource` de `InputFileRole`: definido en el dominio pero ninguna corrida lo captura
  (`src/FonPrebel/Domain/ValueObjects/InputFileRole.cs:15-16`; `src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:134-142`) — `TBD (owner: TBD)`.
- La fase 5 (informe) tiene tres subprocesos en el catálogo pero la corrida no la ejecuta
  (`src/FonPrebel/Application/Execution/SubprocessCatalog.cs:42-44`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:83-86`) — `TBD (owner: TBD)`.
