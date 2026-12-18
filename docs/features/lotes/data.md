---
title: Feature lotes — modelo de datos
owner: TBD
sources:
  - src/FonPrebel/Domain/Entities/Batch.cs
  - src/FonPrebel/Domain/Entities/BatchExecution.cs
  - src/FonPrebel/Domain/Entities/PhaseExecution.cs
  - src/FonPrebel/Domain/Entities/BatchRecipient.cs
  - src/FonPrebel/Domain/Entities/ExecutionInputFingerprint.cs
  - src/FonPrebel/Domain/Enums/**
  - src/FonPrebel/Domain/ValueObjects/**
  - src/FonPrebel/Application/Services/BatchService.cs
  - src/FonPrebel/Application/Services/BatchCodeGenerator.cs
  - src/FonPrebel/Application/Services/BatchRecipientService.cs
  - src/FonPrebel/Application/Services/BatchDiscardService.cs
  - src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs
  - src/FonPrebel/Application/Services/PdfReportFiles.cs
  - src/FonPrebel/Application/Services/PdfFileName.cs
  - src/FonPrebel/Application/Services/PhaseExecutionService.cs
  - src/FonPrebel/Application/Services/NotificationReportService.cs
  - src/FonPrebel/Application/Services/NotificationReportData.cs
  - src/FonPrebel/Application/Services/InputFingerprintService.cs
  - src/FonPrebel/Application/Services/FileFingerprintReader.cs
  - src/FonPrebel/Application/Services/EmailSendingService.cs
  - src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs
  - src/FonPrebel/Application/Interfaces/IPhaseExecutionService.cs
  - src/FonPrebel/Application/Interfaces/INotificationReportService.cs
  - src/FonPrebel/Application/Interfaces/INotificationReportWriter.cs
  - src/FonPrebel/Infrastructure/Database/AppDbContext.cs
  - src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs
  - src/FonPrebel/Infrastructure/Database/BatchStateQuery.cs
  - src/FonPrebel/Infrastructure/Database/InputFingerprintStore.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs
  - src/FonPrebel/Infrastructure/Excel/NotificationReportWorkbookWriter.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunReport.cs
  - src/FonPrebel/Infrastructure/Database/Configurations/Batch*.cs
  - src/FonPrebel/Infrastructure/Database/Configurations/PhaseExecutionEntityConfiguration.cs
  - src/FonPrebel/Infrastructure/Database/Configurations/ExecutionInputFingerprintEntityConfiguration.cs
  - src/FonPrebel/Infrastructure/Database/Configurations/ModelConventions.cs
  - src/FonPrebel/Infrastructure/Database/Configurations/UtcDateTimeToTextConverter.cs
  - src/FonPrebel/Infrastructure/Database/Configurations/EnumTextConversion.cs
  - src/FonPrebel/Infrastructure/Database/Migrations/**
verified: 07804d0
status: current
---

# Feature lotes — modelo de datos

Tablas del lote y de su ejecución en la base local SQLite. Las cinco están declaradas como `DbSet` en
`AppDbContext` (`src/FonPrebel/Infrastructure/Database/AppDbContext.cs:18-24,30`) y definidas por las
migraciones `InitialCreate` (`src/FonPrebel/Infrastructure/Database/Migrations/20261106210417_InitialCreate.cs:27-179`)
y `AddPlanillaRestorePoint` (`src/FonPrebel/Infrastructure/Database/Migrations/20261201150000_AddPlanillaRestorePoint.cs:16-29`).
`BatchRecipient` suma el inicio y la duración del último intento de envío con `AddSendTiming`
(`src/FonPrebel/Infrastructure/Database/Migrations/20261215200000_AddSendTiming.cs`).
Las otras dos tablas del contexto no son de esta feature: `EmailConfiguration` → [correo/data.md](../correo/data.md);
`AppConfiguration` → [config](../../operations/config.md).

## Diagrama de entidades

```mermaid
erDiagram
    BATCH ||--o{ BATCHEXECUTION : "tiene"
    BATCHEXECUTION ||--o{ PHASEEXECUTION : "registra"
    BATCHEXECUTION ||--o{ EXECUTIONINPUTFINGERPRINT : "huellas de entrada"
    BATCHEXECUTION |o--o{ BATCHEXECUTION : "reanuda"
    BATCH ||--o{ BATCHRECIPIENT : "jubilados"
    BATCH {
        INTEGER Id PK
        TEXT Code UK "identificador legible, unico"
        INTEGER PeriodYear
        INTEGER PeriodMonth
        TEXT Status "BatchStatus"
        TEXT CreatedAtUtc
        TEXT CreatedBy
        TEXT Notes "opcional"
    }
    BATCHEXECUTION {
        INTEGER Id PK
        INTEGER BatchId FK
        INTEGER Number "1, 2, 3..."
        TEXT Status "BatchStatus"
        TEXT StartedAtUtc
        TEXT FinishedAtUtc "nulo mientras corre"
        TEXT LastCheckpointAtUtc "nunca escrita"
        INTEGER ResumedFromExecutionId FK "opcional"
        TEXT PlanillaPath "opcional"
        TEXT PlanillaBackupPath "opcional"
    }
    PHASEEXECUTION {
        INTEGER Id PK
        INTEGER BatchExecutionId FK
        INTEGER Phase "1 a 5"
        TEXT Status "PhaseStatus"
        TEXT StartedAtUtc "opcional"
        TEXT FinishedAtUtc "opcional"
        INTEGER ProcessedCount
        INTEGER TotalCount "opcional"
        TEXT LastErrorCode "opcional"
        TEXT LastErrorMessage "opcional"
    }
    BATCHRECIPIENT {
        INTEGER Id PK
        INTEGER BatchId FK
        TEXT Cedula "normalizada sin puntos"
        TEXT FullName "opcional"
        TEXT Email "opcional"
        TEXT PdfStatus "PdfStatus"
        TEXT PdfPath "opcional"
        TEXT SendStatus "SendStatus"
        INTEGER SendAttemptCount "nunca escrito"
        TEXT LastAttemptAtUtc "opcional"
        TEXT ConfirmedAtUtc "opcional"
        TEXT LastErrorCode "opcional"
        TEXT LastErrorMessage "opcional"
        TEXT LastSendStartedAtUtc "opcional"
        INTEGER LastSendDurationMs "opcional"
        TEXT UpdatedAtUtc
    }
    EXECUTIONINPUTFINGERPRINT {
        INTEGER Id PK
        INTEGER BatchExecutionId FK
        TEXT Role "Consolidated, AnalystFile o PolicySource"
        TEXT FilePath
        INTEGER FileSizeBytes
        TEXT FileModifiedAtUtc
        TEXT Sha256 "64 hex en mayuscula"
        TEXT CapturedAtUtc
    }
```

## Convenciones de almacenamiento

- Toda fecha se guarda en `TEXT` con ISO-8601 en UTC y se pasa a hora local sólo al mostrarse
  (`src/FonPrebel/Infrastructure/Database/Configurations/ModelConventions.cs:15-20`;
  `src/FonPrebel/Infrastructure/Database/Configurations/UtcDateTimeToTextConverter.cs:6-17`).
- Las enumeraciones se guardan en `TEXT` con el nombre del valor
  (`src/FonPrebel/Infrastructure/Database/Configurations/EnumTextConversion.cs:6-14`;
  `src/FonPrebel/Infrastructure/Database/Configurations/BatchEntityConfiguration.cs:21-24`).
- Las claves primarias son `INTEGER` autogeneradas
  (`src/FonPrebel/Infrastructure/Database/Migrations/AppDbContextModelSnapshot.cs:42-44`).
- El esquema no declara límites de longitud para los textos: los recortes son de aplicación (p. ej. motivo de
  fase a 1000 y código de error a 40 caracteres, `src/FonPrebel/Application/Services/PhaseExecutionService.cs:19,79-93`).

## Diccionario de datos

### `Batch` — el lote (`src/FonPrebel/Domain/Entities/Batch.cs:4-35`)

| Campo | Tipo | Significado | Valores válidos | Unidades / precisión | Lo escribe |
|---|---|---|---|---|---|
| `Id` | INTEGER PK | Clave técnica | entero | — | SQLite (`src/FonPrebel/Infrastructure/Database/Migrations/AppDbContextModelSnapshot.cs:42-44`) |
| `Code` | TEXT, único | Identificador legible del lote | patrón provisional `AAAA-MM-NNN`, p. ej. `2026-11-002`; no repetido | 3 dígitos de secuencia en el patrón provisional | `BatchService.BuildBatch` con `BatchCodeGenerator.Generate` (`src/FonPrebel/Application/Services/BatchService.cs:268-271`; `src/FonPrebel/Application/Services/BatchCodeGenerator.cs:62-67`) |
| `PeriodYear` | INTEGER | Año del periodo | 1 a 9999 | año de 4 dígitos | `RunBatchRecorder.OpenAsync` con el año actual (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:105-111`); validado en `BatchService.CreateAsync` (`src/FonPrebel/Application/Services/BatchService.cs:52-57`) |
| `PeriodMonth` | INTEGER | Mes del periodo | 1 a 12 | — | `RunBatchRecorder.OpenAsync` con el mes actual (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:105-111`); validado en `BatchService.CreateAsync` (`src/FonPrebel/Application/Services/BatchService.cs:52-57`) |
| `Status` | TEXT | Estado del lote, ver [states](states.md) | `LISTO`, `EJECUTANDO`, `PAUSADO_POR_INCONSISTENCIA`, `VALIDANDO_RECUPERACION`, `LISTO_PARA_REANUDAR`, `COMPLETADO`, `CANCELADO`, `CANCELADO_POR_ANALISTA`, `TERMINADO_POR_ANALISTA` (`src/FonPrebel/Domain/Enums/BatchStatus.cs:7-36`) | — `BatchService.BuildBatch` (`src/FonPrebel/Application/Services/BatchService.cs:271`); `BatchStore` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:132,222,287,332`) |
| `CreatedAtUtc` | TEXT | Momento de creación | ISO-8601 UTC | resolución del reloj del equipo | `BatchService.BuildBatch` (`src/FonPrebel/Application/Services/BatchService.cs:264,272`) |
| `CreatedBy` | TEXT | Usuario de Windows que abrió el lote | texto no vacío | — | `Environment.UserName` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:110`), recortado en `BatchService.BuildBatch` (`src/FonPrebel/Application/Services/BatchService.cs:273`) |
| `Notes` | TEXT, nulo | Observación libre del analista; no es una columna del Excel | texto o nulo | — | `BatchService.BuildBatch` (`src/FonPrebel/Application/Services/BatchService.cs:274`); hoy ninguna pantalla lo envía (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:109-111`) |

Índices: `Code` único, `(PeriodYear, PeriodMonth)` y `Status`
(`src/FonPrebel/Infrastructure/Database/Configurations/BatchEntityConfiguration.cs:29-31`).

### `BatchExecution` — cada intento o reanudación del lote (`src/FonPrebel/Domain/Entities/BatchExecution.cs:7-56`)

| Campo | Tipo | Significado | Valores válidos | Unidades / precisión | Lo escribe |
|---|---|---|---|---|---|
| `Id` | INTEGER PK | Clave técnica | entero | — | SQLite |
| `BatchId` | INTEGER FK → `Batch.Id` | Lote al que pertenece | lote existente; borrado restringido | — | `BatchService.BuildBatch` (`src/FonPrebel/Application/Services/BatchService.cs:277-283`); `BatchStore.AddResumeExecutionAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:199`) |
| `Number` | INTEGER | Número de ejecución dentro del lote | 1, 2, 3…; único por lote | — | `BatchService.BuildBatch` (`src/FonPrebel/Application/Services/BatchService.cs:279`, valor 1); `BatchStore.AddResumeExecutionAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:200`, la anterior + 1) |
| `Status` | TEXT | Estado de la ejecución, ver [states](states.md) | mismos valores que `Batch.Status` | — | `BatchService.BuildBatch` (`src/FonPrebel/Application/Services/BatchService.cs:280`); `BatchStore` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:128-133,201,212,222,282-288,328-333`) |
| `StartedAtUtc` | TEXT | Momento de inicio | ISO-8601 UTC | resolución del reloj del equipo | `BatchService.BuildBatch` (`src/FonPrebel/Application/Services/BatchService.cs:281`); `BatchStore.AddResumeExecutionAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:202`) |
| `FinishedAtUtc` | TEXT, nulo | Momento de fin | ISO-8601 UTC o nulo | — | `BatchStore` al cerrar (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:213,283`) |
| `LastCheckpointAtUtc` | TEXT, nulo | Último punto de control confirmado | nulo hoy | — | **ninguna ruta lo escribe**; sólo se lee (`src/FonPrebel/Infrastructure/Database/BatchStateQuery.cs:220`) |
| `ResumedFromExecutionId` | INTEGER FK → `BatchExecution.Id`, nulo | Ejecución de la que esta es reanudación | ejecución anterior del mismo lote o nulo | — | `BatchStore.AddResumeExecutionAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:203`) |
| `PlanillaPath` | TEXT, nulo | Ruta original de la PLANILLA escrita, destino de la restauración al cancelar | ruta absoluta o nulo | — | `BatchStore.SetPlanillaRestorePointAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs:52`) desde `RunBatchRecorder.RecordPlanillaRestorePointAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:224-230`), llamado en `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:167` |
| `PlanillaBackupPath` | TEXT, nulo | Ruta exacta del respaldo verificado que usó esa escritura | ruta absoluta o nulo | — | `BatchStore.SetPlanillaRestorePointAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs:53`) |

Índices: `(BatchId, Number)` único y `ResumedFromExecutionId`
(`src/FonPrebel/Infrastructure/Database/Configurations/BatchExecutionEntityConfiguration.cs:26,34-37`).

### `PhaseExecution` — estado y horas de cada fase (`src/FonPrebel/Domain/Entities/PhaseExecution.cs:4-38`)

| Campo | Tipo | Significado | Valores válidos | Unidades / precisión | Lo escribe |
|---|---|---|---|---|---|
| `Id` | INTEGER PK | Clave técnica | entero | — | SQLite |
| `BatchExecutionId` | INTEGER FK → `BatchExecution.Id` | Ejecución de la fase | ejecución existente; borrado restringido | — | `BatchService.BuildBatch` (`src/FonPrebel/Application/Services/BatchService.cs:282`); `BatchStore.AddResumeExecutionAsync` (`src/FonPrebel/Infrastructure/Database/BatchStore.cs:204`) |
| `Phase` | INTEGER | Número de fase | 1 a 5 (`PhaseCatalog.Count`) | — | `PhaseCatalog.CreatePending` (`src/FonPrebel/Domain/ValueObjects/PhaseCatalog.cs:13-22`) |
| `Status` | TEXT | Estado de la fase, ver [states](states.md) | `PENDIENTE`, `EN_EJECUCION`, `ESPERANDO_CONFIRMACION`, `COMPLETADA`, `FALLIDA`, `CANCELADA` (`src/FonPrebel/Domain/Enums/PhaseStatus.cs:7-26`) | — | `PhaseCatalog.CreatePending` (`src/FonPrebel/Domain/ValueObjects/PhaseCatalog.cs:21`); `PhaseExecutionStore` (`src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:74,124`) |
| `StartedAtUtc` | TEXT, nulo | Momento de inicio | ISO-8601 UTC o nulo | — | `PhaseExecutionStore` (`src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:75,126`) |
| `FinishedAtUtc` | TEXT, nulo | Momento de fin | ISO-8601 UTC o nulo | — | `PhaseExecutionStore.CloseAsync` (`src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:127`) |
| `ProcessedCount` | INTEGER | Avance de la fase | ≥ 0 | elementos procesados (filas, grupos, PDFs o correos según la fase) | `PhaseExecutionStore.CloseAsync` (`src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:128`) |
| `TotalCount` | INTEGER, nulo | Universo de la fase | ≥ 0 o nulo | mismos elementos que `ProcessedCount` | `PhaseExecutionStore` (`src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:76,129`) |
| `LastErrorCode` | TEXT, nulo | Código estable del último error | texto ≤ 40 caracteres (se recorta); obligatorio si el estado es `FALLIDA` | — | `PhaseExecutionStore.CloseAsync` (`src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:130`); recorte y validación en `PhaseExecutionService` (`src/FonPrebel/Application/Services/PhaseExecutionService.cs:19,79-84`) |
| `LastErrorMessage` | TEXT, nulo | Mensaje del último error para pantalla y `errores.log` | texto ≤ 1000 caracteres (se recorta); nunca con secretos | — | `PhaseExecutionStore.CloseAsync` (`src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs:131`); recorte en `PhaseExecutionService.CloseAsync` (`src/FonPrebel/Application/Services/PhaseExecutionService.cs:93`; `MaxErrorLength` en `src/FonPrebel/Application/Interfaces/IPhaseExecutionService.cs:23`) |

Índice: `(BatchExecutionId, Phase)` único
(`src/FonPrebel/Infrastructure/Database/Configurations/PhaseExecutionEntityConfiguration.cs:26`).

### `BatchRecipient` — un jubilado dentro del lote (`src/FonPrebel/Domain/Entities/BatchRecipient.cs:4-50`)

| Campo | Tipo | Significado | Valores válidos | Unidades / precisión | Lo escribe |
|---|---|---|---|---|---|
| `Id` | INTEGER PK | Clave técnica | entero | — | SQLite |
| `BatchId` | INTEGER FK → `Batch.Id` | Lote del jubilado | lote existente; borrado restringido | — | `BatchRecipientService.RegisterAsync` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:80`) |
| `Cedula` | TEXT | Cédula del asociado, normalizada | sin puntos ni espacios (`Cedula.Normalize`, `src/FonPrebel/Domain/ValueObjects/Cedula.cs:14-36`); única por lote | tal cual, sin dígito verificador ni relleno | `BatchRecipientService.RegisterAsync` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:62,81`) |
| `FullName` | TEXT, nulo | Nombre completo del asociado | texto o nulo | — | `BatchRecipientService.RegisterAsync` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:82`) desde la PLANILLA (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:160-163`) |
| `Email` | TEXT, nulo | Correo del jubilado; nulo o vacío significa «no notificable» | texto o nulo | — | `BatchRecipientService.RegisterAsync` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:83`) desde la columna CORREO ELECTRÓNICO de la PLANILLA (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:155-163`) |
| `PdfStatus` | TEXT | Estado del PDF del jubilado | `PENDIENTE`, `GENERADO`, `FALLIDO`, `DESCARTADO` (`src/FonPrebel/Domain/Enums/PdfStatus.cs:7-23`) | — | `BatchRecipientService.RegisterAsync` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:84`); `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:88-90,110-115`; `BatchDiscardService` (`src/FonPrebel/Application/Services/BatchDiscardService.cs:114`) |
| `PdfPath` | TEXT, nulo | Ruta completa del PDF generado, con el nombre del jubilado y la subcarpeta del lote ([rutas de los PDFs](#rutas-de-los-pdfs)) | ruta absoluta o nulo; una ruta nula no borra la guardada | — | `BatchRecipientStore.UpdatePdfAsync` (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:165-168`) desde `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:89` y `src/FonPrebel/Application/Services/BatchDiscardService.cs:114,141` |
| `SendStatus` | TEXT | Estado del envío del correo | `PENDIENTE`, `ENVIANDO`, `ENVIADO`, `FALLIDO`, `INCIERTO` (`src/FonPrebel/Domain/Enums/SendStatus.cs:7-23`) | — | `BatchRecipientService.RegisterAsync` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:85`); `src/FonPrebel/Application/Services/EmailSendingService.cs:221-238,304-327`; `BatchRecipientStore.UpdateSendAsync` (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:236`) |
| `SendAttemptCount` | INTEGER | Intentos de envío realizados | 0 hoy | — | **nunca se escribe**; queda en 0 (`src/FonPrebel/Infrastructure/Database/Configurations/BatchRecipientEntityConfiguration.cs:28`) |
| `LastAttemptAtUtc` | TEXT, nulo | Momento del último intento | ISO-8601 UTC o nulo; sólo se escribe si el estado destino no es `PENDIENTE` | — | `BatchRecipientStore.UpdateSendAsync` (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:241-245`) |
| `ConfirmedAtUtc` | TEXT, nulo | Momento de la confirmación de envío | ISO-8601 UTC o nulo; sólo con `ENVIADO` y confirmación obligatoria | — | `BatchRecipientStore.UpdateSendAsync` (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:247-251`); la confirmación es obligatoria en `BatchRecipientService.UpdateSendStatusAsync` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:152-158`) |
| `LastErrorCode` | TEXT, nulo | Código estable del último error | texto o nulo (p. ej. `SIN_PDF`, `ENVIO_FALLIDO`) | — | `BatchRecipientStore.UpdateSendAsync` (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:237`) desde el envío (`src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs:84-115,209-243`) |
| `LastErrorMessage` | TEXT, nulo | Mensaje del último error; nunca con secretos | texto o nulo | — | `BatchRecipientStore` (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:172,238`); también el motivo de un PDF fallido (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:90,115`) |
| `LastSendStartedAtUtc` | TEXT, nulo | Inicio del último intento de envío (S106) | ISO-8601 UTC o nulo; se registra al pasar a `ENVIANDO` y se limpia al volver a `PENDIENTE` | — | `BatchRecipientStore.UpdateSendAsync` con `ApplySendTiming` (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs`) |
| `LastSendDurationMs` | INTEGER, nulo | Duración del último intento de envío terminado (S106) | milisegundos ≥ 0 o nulo; se limpia al pasar a `ENVIANDO` y se calcula al pasar a `ENVIADO` o `FALLIDO`; un `INCIERTO` no inventa duración | milisegundos | `BatchRecipientStore.UpdateSendAsync` con `ApplySendTiming` (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs`) |
| `UpdatedAtUtc` | TEXT | Momento de la última actualización del registro | ISO-8601 UTC | — | `BatchRecipientService.RegisterAsync` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:86`); `BatchRecipientStore` (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:174,239`) |

Índices: `(BatchId, Cedula)` único, `(BatchId, SendStatus)` y `(BatchId, PdfStatus)`
(`src/FonPrebel/Infrastructure/Database/Configurations/BatchRecipientEntityConfiguration.cs:31-33`).

### `ExecutionInputFingerprint` — huella de un archivo de entrada (`src/FonPrebel/Domain/Entities/ExecutionInputFingerprint.cs:7-35`)

| Campo | Tipo | Significado | Valores válidos | Unidades / precisión | Lo escribe |
|---|---|---|---|---|---|
| `Id` | INTEGER PK | Clave técnica | entero | — | SQLite |
| `BatchExecutionId` | INTEGER FK → `BatchExecution.Id` | Ejecución que usó el archivo | ejecución existente; borrado restringido | — | `InputFingerprintService` (`src/FonPrebel/Application/Services/InputFingerprintService.cs:93`); `InputFingerprintStore` (`src/FonPrebel/Infrastructure/Database/InputFingerprintStore.cs:62`) |
| `Role` | TEXT | Papel del archivo | `Consolidated`, `AnalystFile`, `PolicySource` (`src/FonPrebel/Domain/ValueObjects/InputFileRole.cs:10-19`); un papel fuera de esa lista no se registra (`src/FonPrebel/Application/Services/InputFingerprintService.cs:64-69`) | — | `RunBatchRecorder.OpenAsync` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:136-142`), hoy sólo `Consolidated` y `AnalystFile` |
| `FilePath` | TEXT | Ruta completa usada en la ejecución | ruta absoluta | — | `InputFingerprintService` (`src/FonPrebel/Application/Services/InputFingerprintService.cs:95`) desde `FileFingerprintReader` (`src/FonPrebel/Application/Services/FileFingerprintReader.cs:56`) |
| `FileSizeBytes` | INTEGER | Tamaño del archivo | ≥ 0 | bytes | `FileFingerprintReader.ComputeAsync` (`src/FonPrebel/Application/Services/FileFingerprintReader.cs:57`) |
| `FileModifiedAtUtc` | TEXT | Última modificación del archivo | ISO-8601 UTC | — | `FileFingerprintReader.ComputeAsync` (`src/FonPrebel/Application/Services/FileFingerprintReader.cs:58`) |
| `Sha256` | TEXT | Hash `SHA-256` del contenido | 64 caracteres hexadecimales en mayúscula; al comparar no distingue mayúsculas | — | `FileFingerprintReader.ComputeAsync` (`src/FonPrebel/Application/Services/FileFingerprintReader.cs:50,59`); comparación en `InputFingerprintService.Compare` (`src/FonPrebel/Application/Services/InputFingerprintService.cs:176`) |
| `CapturedAtUtc` | TEXT | Momento de la captura | ISO-8601 UTC; el mismo valor para todas las huellas capturadas juntas | — | `InputFingerprintService.CaptureAsync` (`src/FonPrebel/Application/Services/InputFingerprintService.cs:57,99`) |

Índice: `(BatchExecutionId, Role)`, no único
(`src/FonPrebel/Infrastructure/Database/Configurations/ExecutionInputFingerprintEntityConfiguration.cs:27`);
la unicidad por papel la aplica `InputFingerprintStore.SaveAsync`, que reemplaza la fila del mismo papel
(`src/FonPrebel/Infrastructure/Database/InputFingerprintStore.cs:60-79`).

## Rutas de los PDFs

S111 y S112 (spec 0.41, §3 Fase 3 y §2.28 r9): el PDF de cada jubilado se llama como su `NOMBRE ASOCIADO` —no como
la cédula— y vive en una subcarpeta por lote, tanto en la salida como en los descartados.

- **Generado:** `<carpeta de salida>\<AAAA>\<MM>\<código del lote>\<nombre del jubilado>.pdf`, con el año y el mes
de la pestaña de la PLANILLA (§2.28 r15) y el código `AAAA-MM-NNN` del lote (`Batch.Code`).
- **Nombre del archivo:** `PdfFileName` toma el nombre completo del jubilado, reemplaza por `_` los caracteres
inválidos de Windows (`\ / : * ? " < > |`) y los de control, colapsa espacios repetidos, quita espacios y punto
finales, recorta a 100 caracteres contando `.pdf` y, si el nombre queda vacío, usa la cédula. Si en la carpeta
ya existe un archivo con ese nombre, agrega ` (2)`, ` (3)`… sin pisar el existente.
- **Contraseña:** no cambia; el PDF se sigue cifrando con la cédula sin puntos (`PdfReportBuilder.Protect`).
- **Descartado al cancelar:** `<carpeta de descartados>\<AAAA>\<MM>[ (n)]\<código del lote>\<nombre>.pdf`,
conservando la enumeración `12 (1)`, `12 (2)`… de `DiscardedFolderPolicy.NextPeriodFolder` cuando la carpeta del
mes ya existe. La copia de evidencia de la PLANILLA escrita, con fecha y hora, se guarda directamente en la carpeta
del período de descartados, sin la subcarpeta del lote.
- **Base y correo:** `BatchRecipient.PdfPath` guarda la ruta completa con el nombre y la subcarpeta nuevos, y el
correo adjunta el archivo con ese mismo nombre.

## Informe de notificaciones (Fase 5)

S118 y S119 (spec 0.43, §3 Fase 5): terminada la Fase 4 y sin correos pendientes por enviar o reintentar, el play
ofrece «Generar informe de notificaciones» y ejecuta la Fase 5. La fase se registra en `PhaseExecution` como
`EN_EJECUCION` y luego `COMPLETADA` con sus contadores, y el lote queda `COMPLETADO`.

El informe tiene **dos tablas y nada más**: la hoja «Notificados» y la hoja «No notificados» (T79). El libro no
tiene una tercera hoja —la antigua hoja «Fases» se retiró porque el analista la consideró sin valor— y el modelo
de datos del informe (`NotificationReport`) sólo lleva esas dos tablas y la identificación del lote.

- **Archivo:** `Informe de notificaciones <código del lote>.xlsx` en
`<carpeta de salida>\<AAAA>\<MM>\<código del lote>\`, la misma subcarpeta de los PDFs del lote
(`PdfReportFiles.BatchFolder`). Se escribe en un solo paso con temporal en la carpeta y reemplazo atómico
(`AtomicFileReplacement`); no queda un Excel a medias. Sin carpeta de salida configurada no se escribe archivo: la
fase queda registrada en el historial sin fallar.
- **Hoja «Notificados»:** columnas `CÉDULA`, `NOMBRE`, `CORREO` y `FECHA DE ENVÍO`. Incluye sólo destinatarios
`ENVIADO` con su `ConfirmedAtUtc`.
- **Hoja «No notificados»:** columnas `CÉDULA`, `NOMBRE`, `CORREO`, `ESTADO` y `MOTIVO`. Incluye `FALLIDO`,
`INCIERTO`, `PENDIENTE` y los omitidos (sin PDF, sin correo o con correo no válido), con su estado y su motivo;
cuando no hay motivo se escribe «—».
- **Dos hojas, dos tablas:** el libro escrito por `NotificationReportWorkbookWriter` tiene exactamente las hojas
«Notificados» y «No notificados», cada una con la identificación del lote (código, período y fecha de generación)
encima de su tabla; ninguna otra hoja.
- **Datos:** salen de los destinatarios del lote (`BatchRecipient`) leídos con `IBatchRecipientService.ListAsync`,
sólo lectura.

## Consultas de solo lectura

La pantalla **Métricas** (S120) lee los destinatarios de todos los lotes del filtro con
`IBatchRecipientService.ListByBatchIdsAsync` (`src/FonPrebel/Application/Interfaces/IBatchRecipientService.cs`) en
una sola consulta sobre `BatchRecipient`, y calcula los totales en memoria (`MetricsTotals.From`). El desglose de
lotes cuenta cada estado en una sola línea —`TERMINADO_POR_ANALISTA` y los `LISTO`/`LISTO_PARA_REANUDAR` van en
línea propia— y el de envíos separa los destinatarios sin correo válido de los pendientes de enviar; los PDFs
`DESCARTADO` tienen su propia línea en lugar de contarse como pendientes.

## Reglas de dinero

Ninguna de las cinco tablas guarda importes ni monedas: sus columnas son identificadores, estados, fechas,
textos y contadores
(`src/FonPrebel/Infrastructure/Database/Migrations/AppDbContextModelSnapshot.cs:40-186,227-306`). Los importes
viven en la PLANILLA y en el PDF; moneda, precisión y redondeo corresponden a esas features
([planilla](../planilla/README.md)).

## Retención

El esquema no borra en cascada: todas las claves foráneas de estas tablas son `DeleteBehavior.Restrict`
(`src/FonPrebel/Infrastructure/Database/Configurations/BatchExecutionEntityConfiguration.cs:28-37`;
`src/FonPrebel/Infrastructure/Database/Configurations/PhaseExecutionEntityConfiguration.cs:28-31`; `src/FonPrebel/Infrastructure/Database/Configurations/BatchRecipientEntityConfiguration.cs:35-38`;
`src/FonPrebel/Infrastructure/Database/Configurations/ExecutionInputFingerprintEntityConfiguration.cs:29-32`), y el historial no debe sobrescribirse ni eliminarse
(`Specs/especificacion-fon-prebel.md:430-431`). No existe en el código ningún borrado, purga ni archivado de
estas filas: `BatchStateQuery.ListBatchesAsync` devuelve todos los lotes sin filtro ni límite
(`src/FonPrebel/Infrastructure/Database/BatchStateQuery.cs:80-108`). Plazo de retención y procedimiento de
purga — `TBD (owner: TBD)`.

## Open questions

- `BatchExecution.LastCheckpointAtUtc` existe en el esquema pero ninguna ruta la escribe
  (`src/FonPrebel/Infrastructure/Database/Migrations/AppDbContextModelSnapshot.cs:94-96`;
  `src/FonPrebel/Infrastructure/Database/BatchStateQuery.cs:220`): si el punto de control debe persistirse por
  fase o por unidad de trabajo (`Specs/especificacion-fon-prebel.md:3044-3047`) — `TBD (owner: TBD)`.
- `BatchRecipient.SendAttemptCount` no se incrementa en ningún envío
  (`src/FonPrebel/Infrastructure/Database/Configurations/BatchRecipientEntityConfiguration.cs:28`): la política
  de intentos de §2.8 regla 7 (`Specs/especificacion-fon-prebel.md:425-426`) — `TBD (owner: TBD)`.
- `ExecutionInputFingerprint.Role` admite `PolicySource` pero ninguna corrida lo captura
  (`src/FonPrebel/Domain/ValueObjects/InputFileRole.cs:16`;
  `src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:136-142`): si la póliza debe quedar
  huellizada — `TBD (owner: TBD)`.
- Resolución de las marcas de tiempo: se guarda iso-8601 de ida y vuelta
  (`src/FonPrebel/Infrastructure/Database/Configurations/UtcDateTimeToTextConverter.cs:12-17`), pero la
  resolución efectiva la fija el reloj del equipo y no hay requisito escrito — `TBD (owner: TBD)`.
- Campos con datos personales (`Cedula`, `FullName`, `Email`): su clasificación y controles están en
  [data-classification](../../security/data-classification.md) y no se repiten acá.
- Plazo de retención de lotes e historial (`Specs/especificacion-fon-prebel.md:2178-2190`) — `TBD (owner: TBD)`.
