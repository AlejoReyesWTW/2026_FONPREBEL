---
title: Feature — planilla — datos
owner: TBD
sources:
  - src/FonPrebel/Domain/ValueObjects/InputFileRole.cs
  - src/FonPrebel/Domain/ValueObjects/Cedula.cs
  - src/FonPrebel/Domain/Entities/ExecutionInputFingerprint.cs
  - src/FonPrebel/Application/Interfaces/IPlanillaFillCalculator.cs
  - src/FonPrebel/Application/Interfaces/BatchSnapshots.cs
  - src/FonPrebel/Application/Services/BatchResumeService.cs
  - src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs
  - src/FonPrebel/Infrastructure/Database/Configurations/ExecutionInputFingerprintEntityConfiguration.cs
  - src/FonPrebel/Infrastructure/Database/InputFingerprintStore.cs
  - src/FonPrebel/Application/Services/InputFingerprintService.cs
  - src/FonPrebel/Application/Services/FileFingerprintReader.cs
  - src/FonPrebel/Application/Services/Planilla*.cs
  - src/FonPrebel/Application/Services/AmountText.cs
  - src/FonPrebel/Application/Services/PdfReport*.cs
  - src/FonPrebel/Application/Services/BatchDiscardService.cs
  - src/FonPrebel/Application/Validation/ExcelColumnMap.cs
  - src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs
  - src/FonPrebel/Infrastructure/Excel/AtomicFileReplacement.cs
  - src/FonPrebel/Infrastructure/Database/Migrations/20261201150000_AddPlanillaRestorePoint.cs
  - src/FonPrebel/Infrastructure/Database/Migrations/AppDbContextModelSnapshot.cs
  - src/FonPrebel/Infrastructure/Database/AppDbContext.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs
verified: 07804d0
status: current
---

# Modelo de datos — planilla

Qué datos posee esta capacidad. El diccionario completo de las tablas `Batch`, `BatchExecution`, `PhaseExecution` y `BatchRecipient` vive en [lotes — datos](../lotes/data.md); acá sólo se documenta lo que esta capacidad escribe en ellas y la única tabla de la que es dueña: `ExecutionInputFingerprint`.

## Roles de los archivos de entrada (`InputFileRole`)

Los papeles que admite la tabla `ExecutionInputFingerprint` (`src/FonPrebel/Domain/ValueObjects/InputFileRole.cs:7-23`):

| Papel | Valor en la base | Significado | ¿Se captura en la corrida? | Código |
|---|---|---|---|---|
| Consolidado | `Consolidated` | Consolidado anual de la ruta 1: la BASE que se lee | sí, con la ruta `Inputs.ConsolidadoPath` | `src/FonPrebel/Domain/ValueObjects/InputFileRole.cs:10`; `src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:138` |
| Archivo del analista | `AnalystFile` | La PLANILLA que la fase 2 completa | sí, con la ruta `Inputs.PlanillaPath` | `src/FonPrebel/Domain/ValueObjects/InputFileRole.cs:13`; `src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:139` |
| Archivo de póliza | `PolicySource` | Archivo de póliza de la ruta 2 | **no**: está definido en `Known` pero no hay captura en el código de producción | `src/FonPrebel/Domain/ValueObjects/InputFileRole.cs:16`; `src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:135-140` |

Un papel fuera de `Known` se rechaza antes de tocar la base (`src/FonPrebel/Application/Services/InputFingerprintService.cs:64-69`; `src/FonPrebel/Domain/ValueObjects/InputFileRole.cs:22-23`).

## Mapa de hojas y columnas

Las columnas se ubican **por el nombre del encabezado, nunca por la posición** (`src/FonPrebel/Application/Validation/ExcelColumnMap.cs:77-108`). La comparación normaliza el encabezado: sin tildes, en mayúsculas, con espacios internos colapsados (`src/FonPrebel/Application/Validation/ExcelColumnMap.cs:24`), de modo que «COMPAÑÍA» y «COMPAÑIA» son la misma columna. Las hojas concretas (nombres de hoja de la BASE y de la PLANILLA) son configuración, no datos: `Inputs.ConsolidadoSheet` e `Inputs.PlanillaSheet` (`src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:28-30`, ver [configuración](../../operations/config.md)).

| Encabezado | Lo exige | Uso | Código |
|---|---|---|---|
| `CEDULA ASOCIADO` | BASE, PLANILLA y PDF | Clave del jubilado; se arrastra hacia abajo cuando la celda viene vacía | `src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:33,51-57`; `src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:126-129`; `src/FonPrebel/Application/Services/PdfReportDocuments.cs:84,97` |
| `# PÓLIZA` | BASE, PLANILLA y PDF | Número de póliza; una fila es «fila de póliza» sólo si trae un número (todos dígitos ASCII) | `src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:34,197-198`; `src/FonPrebel/Application/Services/PdfReportDocuments.cs:89,97` |
| `CUOTA MENSUAL` | BASE, PLANILLA y PDF | Importe por fila: se **lee** de la BASE y se **escribe** en la PLANILLA; el PDF lo muestra | `src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:35,92`; `src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookSheetEditor.cs:25`; `src/FonPrebel/Application/Services/PdfReportDocuments.cs:90` |
| `TOTAL MENSUAL POLIZA` | sólo PLANILLA y PDF | Total del grupo de póliza: se escribe como **fórmula** con su resultado en caché | `src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:36,55-57`; `src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookSheetEditor.cs:76-77`; `src/FonPrebel/Application/Services/PdfReportDocuments.cs:91` |
| `NOMBRE ASOCIADO` | PDF | Nombre del asociado en la identificación del documento | `src/FonPrebel/Application/Services/PdfReportDocuments.cs:85,97` |
| `RIESGO ASEGURADO` | PDF | Columna del detalle del documento | `src/FonPrebel/Application/Services/PdfReportDocuments.cs:86,97` |
| `COMPAÑÍA` | PDF | Columna del detalle del documento | `src/FonPrebel/Application/Services/PdfReportDocuments.cs:87,97` |
| `CONCEPTO` | PDF | Columna del detalle; cuando no hay póliza, el texto del concepto también ocupa `# PÓLIZA` en el PDF | `src/FonPrebel/Application/Services/PdfReportDocuments.cs:88,97`; `src/FonPrebel/Application/Services/PdfReportLayout.cs:112-113` |
| `CORREO ELECTRÓNICO` | opcional (PDF) | De acá sale el correo del jubilado que la fase 3 registra en el lote; si la hoja no la trae, queda nulo y la fase sigue | `src/FonPrebel/Application/Services/PdfReportDocuments.cs:94,238-242`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:157-163` |

Si falta una columna obligatoria, el plan de llenado queda bloqueado con el motivo (`src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:61-75`; `src/FonPrebel/Application/Interfaces/IPlanillaFillCalculator.cs:84`) y el armado de PDFs queda bloqueado igual (`src/FonPrebel/Application/Services/PdfReportDocuments.cs:121-128`).

## Artefactos de archivo en disco

```mermaid
flowchart LR
    base["BASE (Consolidado 1)<br/>.xlsx de solo lectura"]
    plan["PLANILLA (Consolidado 2)<br/>.xlsx que se escribe en su ruta"]
    backup["Respaldo\\{nombre} - {aaaa-MM-dd HH-mm-ss}.xlsx<br/>verificado por tamaño y SHA-256"]
    temp["{nombre}.escribiendo-{guid}.xlsx<br/>temporal en la misma carpeta"]
    evid["Carpeta de descartados del lote<br/>{nombre} - {marca}.xlsx (evidencia)"]
    pdf["Carpeta de salida<br/>{cédula}.pdf cifrado"]
    desc["Carpeta de descartados del lote<br/>{cédula}.pdf"]
    base -->|"se lee para calcular el plan"| plan
    plan -->|"WorkbookBackup.Create"| backup
    plan -->|"copia para trabajar"| temp
    temp -->|"AtomicFileReplacement.Replace"| plan
    backup -->|"File.Copy si el analista cancela"| plan
    plan -->|"KeepEvidence antes de restaurar"| evid
    plan -->|"relectura en la fase 3"| pdf
    pdf -->|"File.Move al descartar"| desc
```

| Artefacto | Ruta y nombre | Quién lo escribe | Reglas verificadas | Código |
|---|---|---|---|---|
| Respaldo de la PLANILLA | `Respaldo` junto al original; `{nombre} - {aaaa-MM-dd HH-mm-ss}.xlsx`; si el nombre existe, `… (2).xlsx` | `WorkbookBackup.Create` | Copia obligatoria antes de escribir; se verifica tamaño y SHA-256 contra el original; si no coincide se descarta la copia y no se escribe | `src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs:27-29,47-130` |
| Temporal de escritura | `{nombre}.escribiendo-{guid}.xlsx` en la carpeta del original | `AtomicFileReplacement.TemporaryPathNextTo` | El original nunca se abre para escribir; el temporal se borra en el `finally` y los sobrantes de corridas muertas se recogen al empezar la siguiente escritura | `src/FonPrebel/Infrastructure/Excel/AtomicFileReplacement.cs:25-31,67-111`; `src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriter.cs:56-82` |
| Evidencia de la PLANILLA escrita | `{nombre} - {marca}{ext}` dentro de la carpeta del lote descartado | `BatchDiscardService.KeepEvidence` | Se copia **antes** de restaurar el original; si el nombre está ocupado agrega contador | `src/FonPrebel/Application/Services/BatchDiscardService.cs:234-277` |
| Backup restaurado | El mismo archivo de `Respaldo` | `BatchDiscardService.RestorePlanillaAsync` | Se copia encima del original y el respaldo se queda donde estaba | `src/FonPrebel/Application/Services/BatchDiscardService.cs:181-229` |
| PDF por jubilado | `{cédula}.pdf` en `Output.Folder` | `PdfReportFiles.Write` | La cédula se normaliza sin puntos (`Cedula.Normalize`) y es la contraseña; el archivo se escribe de una sola vez ya cifrado | `src/FonPrebel/Application/Services/PdfReportFiles.cs:38-41,59-89`; `src/FonPrebel/Domain/ValueObjects/Cedula.cs:14` |
| PDF descartado | `{cédula}.pdf` en la subcarpeta del código del lote dentro de la carpeta de descartados | `BatchDiscardService.MovePdfsAsync` | Mover, no copiar; si el archivo ya no está se marca `DESCARTADO` igual | `src/FonPrebel/Application/Services/BatchDiscardService.cs:86-177`; `src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs:32` |

## Entidad `ExecutionInputFingerprint`

Dueño: esta capacidad. El `DbSet` existe en `AppDbContext` (`src/FonPrebel/Infrastructure/Database/AppDbContext.cs:30`) y su configuración es `ExecutionInputFingerprintEntityConfiguration` (`src/FonPrebel/Infrastructure/Database/Configurations/ExecutionInputFingerprintEntityConfiguration.cs`): tabla `ExecutionInputFingerprint`, clave `Id`, índice **no único** `(BatchExecutionId, Role)`, FK a `BatchExecution` con borrado `Restrict`.

```mermaid
erDiagram
    BATCH_EXECUTION ||--o{ EXECUTION_INPUT_FINGERPRINT : "tiene huellas por papel"
    EXECUTION_INPUT_FINGERPRINT {
        INTEGER Id PK
        INTEGER BatchExecutionId FK
        TEXT Role
        TEXT FilePath
        INTEGER FileSizeBytes
        TEXT FileModifiedAtUtc
        TEXT Sha256
        TEXT CapturedAtUtc
    }
```

Tipos SQLite tomados de `src/FonPrebel/Infrastructure/Database/Migrations/AppDbContextModelSnapshot.cs:227-263`; el FK y su restricción, de `AppDbContextModelSnapshot.cs:337-345`.

| Campo | Tipo | Significado | Valores válidos | Unidades / precisión | Quién escribe |
|---|---|---|---|---|---|
| `Id` | INTEGER | Clave técnica | entero generado | — | EF Core (`valueGeneratedOnAdd`, `AppDbContextModelSnapshot.cs:229-231`) |
| `BatchExecutionId` | INTEGER | Ejecución que usó el archivo | FK a `BatchExecution.Id` | — | `InputFingerprintService.CaptureAsync` (`InputFingerprintService.cs:93`); `InputFingerprintStore.SaveAsync` lo reasigna a la ejecución recibida (`InputFingerprintStore.cs:62`) |
| `Role` | TEXT | Papel del archivo | `Consolidated`, `AnalystFile`, `PolicySource` | — | `RunBatchRecorder.OpenAsync` (`RunBatchRecorder.cs:135-140`) |
| `FilePath` | TEXT | Ruta completa usada en la ejecución | ruta no vacía | — | `FileFingerprintReader` (ruta pasada tal cual) |
| `FileSizeBytes` | INTEGER | Tamaño del archivo | ≥ 0 | bytes | `FileFingerprintReader.ComputeAsync` (`FileFingerprintReader.cs:50-58`) |
| `FileModifiedAtUtc` | TEXT | Última modificación | fecha UTC | ISO en texto (conversor UTC, `AppDbContextModelSnapshot.cs:240-242`) | `FileFingerprintReader.ComputeAsync` (`FileFingerprintReader.cs:58`) |
| `Sha256` | TEXT | Hash SHA-256 del contenido | 64 caracteres hexadecimales (se compara sin distinguir mayúsculas, `InputFingerprintService.cs:176`) | — | `FileFingerprintReader.ComputeAsync` (`FileFingerprintReader.cs:50`) |
| `CapturedAtUtc` | TEXT | Momento de captura | fecha UTC | ISO en texto | `InputFingerprintService.CaptureAsync` (`InputFingerprintService.cs:57,99`) |

Reglas de escritura y de uso:

- Registrar un papel que ya existe en la ejecución **lo reemplaza** (coincidencia por `Role` dentro de la ejecución); no duplica filas (`src/FonPrebel/Infrastructure/Database/InputFingerprintStore.cs:55-79`).
- Si no se puede calcular la huella de un archivo, **no se registra ninguna** y la captura falla con `InputNotAvailable` (`src/FonPrebel/Application/Services/InputFingerprintService.cs:71-87`). Si la base rechaza el guardado, tampoco queda nada (`src/FonPrebel/Infrastructure/Database/InputFingerprintStore.cs:86-96`).
- La verificación (`VerifyAsync`) **no reescribe**: informa `Matches`, `Modified` (por hash, tamaño o fecha de modificación) o `Unavailable` (archivo ausente o ilegible, nunca contado como coincidencia) (`src/FonPrebel/Application/Services/InputFingerprintService.cs:119-209`). La usa la validación de reanudación (`src/FonPrebel/Application/Services/BatchResumeService.cs:92,156`), que pertenece a [lotes](../lotes/README.md).

## Campos que esta capacidad escribe en entidades de lotes

Diccionario completo y relaciones en [lotes — datos](../lotes/data.md).

| Campo | Tipo SQLite | Significado | Valores válidos | Quién escribe | Código |
|---|---|---|---|---|---|
| `BatchExecution.PlanillaPath` | TEXT, nula | Ruta original de la PLANILLA que la ejecución escribió | ruta no vacía; nula si la ejecución no escribió | `BatchStore.SetPlanillaRestorePointAsync` | `src/FonPrebel/Domain/Entities/BatchExecution.cs:37`; `src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs:52`; `src/FonPrebel/Infrastructure/Database/Migrations/20261201150000_AddPlanillaRestorePoint.cs:24-27` |
| `BatchExecution.PlanillaBackupPath` | TEXT, nula | Ruta exacta del respaldo verificado de esa escritura | ruta no vacía; nula si no hubo escritura | `BatchStore.SetPlanillaRestorePointAsync` | `src/FonPrebel/Domain/Entities/BatchExecution.cs:43`; `src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs:53`; `src/FonPrebel/Infrastructure/Database/Migrations/AppDbContextModelSnapshot.cs:101-105` |
| `BatchRecipient.PdfStatus` | TEXT, requerida | Estado del PDF del jubilado | `PENDIENTE`, `GENERADO`, `FALLIDO`, `DESCARTADO` (ver [estados](states.md)) | fase 3 y descarte | `src/FonPrebel/Application/Services/BatchRecipientService.cs:112-133`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:86-96`; `src/FonPrebel/Application/Services/BatchDiscardService.cs:114`; `src/FonPrebel/Infrastructure/Database/Migrations/AppDbContextModelSnapshot.cs:162-164` |
| `BatchRecipient.PdfPath` | TEXT, nula | Ruta del PDF generado o de su nueva ubicación al descartarlo | ruta; una ruta nula **no borra** la guardada | fase 3 y descarte | `src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:162-168` |
| `BatchRecipient.LastErrorMessage` | TEXT, nula | Motivo del fallo del PDF; se limpia cuando hay PDF | texto sin la ruta del archivo (el nombre es la contraseña) | fase 3 y descarte | `src/FonPrebel/Application/Services/PdfReportFiles.cs:89-102`; `src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:172` |

El punto de restauración se valida al escribirlo: si falta la ruta de la PLANILLA o la del respaldo se rechaza con `InvalidData`; si la ejecución no existe, con `ExecutionNotFound` (`src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs:28-50`). Se considera utilizable cuando ambas rutas tienen texto (`src/FonPrebel/Application/Interfaces/BatchSnapshots.cs:79-83`).

## Reglas de importes (money rules)

Lo que el código dice, literal:

- **Tipo aritmético:** la suma se hace con `decimal`, no con `double` (`src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:383-397`; la clase lo declara en su documentación, `PlanillaFillCalculator.cs:28-29`).
- **Lectura:** un solo lugar decide qué texto es un número y cuánto vale (`src/FonPrebel/Application/Services/AmountText.cs:51-77`): se prueban tres formatos en orden — número tal como lo guarda Excel (punto decimal, sin miles), formato colombiano (punto de miles, coma decimal) y coma de miles con punto decimal (`src/FonPrebel/Application/Services/AmountText.cs:99-103`). No se consulta la cultura del equipo.
- **Escritura en el libro:** el valor se escribe como número decimal canónico con cultura invariante (`src/FonPrebel/Application/Services/AmountText.cs:80-83`; `src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:365-380`); el total se escribe como fórmula `(C5+C6+…)` (o la celda de la propia fila si el grupo tiene una sola) con el total como resultado en caché (`src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookSheetEditor.cs:103-124`; `src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookSheetEditor.cs:76-77`).
- **Comparación:** tolerancia de una millonésima (`0.000001m`), para absorber la diferencia de la coma flotante del resultado en caché de Excel (`src/FonPrebel/Application/Services/AmountText.cs:41,89-92`). La misma tolerancia usan la verificación posterior y el cálculo (`src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriteVerifier.cs:113,170`).
- **Presentación en el PDF:** símbolo `$`, cultura `es-CO`, formato `N0` (separador de miles, **sin decimales**) para cuota, total de grupo y gran total (`src/FonPrebel/Application/Services/PdfReportLayout.cs:40,58,127`). El gran total es la suma de los totales de grupo (`src/FonPrebel/Application/Interfaces/IPdfReportBuilder.cs:53`).
- **Moneda:** `> Inferred:` el símbolo `$` con formato `es-CO` sugiere pesos colombianos, pero el código no declara código de moneda ISO ni tasa de conversión (`src/FonPrebel/Application/Services/PdfReportLayout.cs:58,127`).
- **Redondeo:** el código **no aplica ninguna regla de redondeo propia** a los importes ni al total que escribe en el libro (no hay `Math.Round`/`MidpointRounding` sobre importes; el total es la suma decimal exacta serializada con `ToString(CultureInfo.InvariantCulture)`, `src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:383-397`). El único redondeo es el implícito del formato `N0` al mostrar en el PDF, sin modo declarado (`src/FonPrebel/Application/Services/PdfReportLayout.cs:127`). Regla de redondeo y modo: `TBD (owner: TBD)`.

## Retención

- Cuánto se conservan los respaldos en `Respaldo`, las copias de evidencia, los PDFs de la carpeta de salida, los descartados y las filas de `ExecutionInputFingerprint`: `TBD (owner: TBD)`. El código no borra ninguno de esos artefactos ni define política de purga (no hay rutina de limpieza en `src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs` ni en `src/FonPrebel/Application/Services/BatchDiscardService.cs`).

## Open questions

- Moneda oficial y regla de redondeo de los importes (modo, decimales, quién la define): el código no la declara — `TBD (owner: TBD)`.
- Retención de respaldos, evidencia de la PLANILLA escrita, PDFs y huellas de entrada — `TBD (owner: TBD)`.
- El índice `(BatchExecutionId, Role)` de `ExecutionInputFingerprint` no es único (`AppDbContextModelSnapshot.cs:261`) aunque el servicio reemplaza por papel (`InputFingerprintStore.cs:64-78`): si dos capturas concurrentes de la misma ejecución pueden duplicar un papel — `TBD (owner: TBD)`.
- Captura de `PolicySource`: definido en el vocabulario (`InputFileRole.cs:16`) y sin uso en producción — `TBD (owner: TBD)`.

## Ver también

[README](README.md) · [Estados](states.md) · [Flujos](flows.md) · [lotes — datos](../lotes/data.md) · [clasificación de datos](../../security/data-classification.md) · [configuración](../../operations/config.md)
