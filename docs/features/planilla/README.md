---
title: Feature — planilla (libro mensual y reporte PDF)
owner: TBD
sources:
  - src/FonPrebel/Application/Services/Planilla*.cs
  - src/FonPrebel/Application/Services/AmountText.cs
  - src/FonPrebel/Application/Services/PdfReport*.cs
  - src/FonPrebel/Application/Services/InputFingerprintService.cs
  - src/FonPrebel/Application/Services/BatchDiscardService.cs
  - src/FonPrebel/Application/Services/BatchRecipientService.cs
  - src/FonPrebel/Application/Services/PhaseExecutionService.cs
  - src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs
  - src/FonPrebel/Application/Services/FileFingerprintReader.cs
  - src/FonPrebel/Application/Validation/ExcelColumnMap.cs
  - src/FonPrebel/Domain/ValueObjects/InputFileRole.cs
  - src/FonPrebel/Domain/Enums/PdfStatus.cs
  - src/FonPrebel/Domain/Entities/ExecutionInputFingerprint.cs
  - src/FonPrebel/Infrastructure/Excel/**
  - src/FonPrebel/Infrastructure/Pdf/**
  - src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs
  - src/FonPrebel/Application/Interfaces/IPlanillaFillCalculator.cs
  - src/FonPrebel/Application/Interfaces/IWorkbookWriter.cs
  - src/FonPrebel/Application/Interfaces/IPdfReportBuilder.cs
  - src/FonPrebel/Application/Execution/**
  - src/FonPrebel/Presentation/ViewModels/Execution/**
  - src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs
  - src/FonPrebel/Infrastructure/Database/InputFingerprintStore.cs
verified: 07804d0
status: current
---

# Feature — planilla (libro mensual y reporte PDF)

Es la capacidad del proceso mensual que lee el **Consolidado 1** (la BASE) y la **PLANILLA** (el Consolidado 2), calcula qué celdas llenar, escribe la PLANILLA con respaldo y verificación, guarda el punto de restauración de esa escritura y, si hay carpeta de salida configurada, genera un PDF cifrado por jubilado a partir de la PLANILLA ya escrita.

**Quién la usa:** el analista, desde la pantalla Ejecución (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:93`), que dispara las fases 1 (lectura), 2 (llenado) y 3 (PDFs) en una sola corrida (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:191-296`). El envío de los PDFs por correo pertenece a [correo](../correo/README.md) y el lote, sus ejecuciones y sus estados pertenecen a [lotes](../lotes/README.md).

**Alcance verificado — el PDF sí es de esta capacidad:** la fase 3 no usa otro insumo que la hoja de la PLANILLA que la fase 2 acaba de escribir: la vuelve a leer del archivo (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:88-95`) y arma el documento con `PdfReportDocuments.From` sobre esa hoja (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:95`). La fase 3 se corre inmediatamente después de la fase 2 en la misma corrida (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:291-296`) y su único insumo de datos es la PLANILLA.

## Componentes (C4 nivel 3)

```mermaid
flowchart TB
    subgraph preset["Presentación — pantalla Ejecución"]
        vm["ExecutionViewModel<br/>fases 1, 2 y 3"]
        probe["StartReadinessProbe"]
    end
    subgraph aplicacion["Aplicación"]
        calc["PlanillaFillCalculator"]
        pol["PlanillaPolicyCells"]
        map["ExcelColumnMap"]
        amt["AmountText"]
        pdoc["PdfReportDocuments<br/>PdfReportGrouping / PdfReportLayout"]
        pfiles["PdfReportFiles"]
        fp["InputFingerprintService"]
        disc["BatchDiscardService"]
        rec["BatchRecipientService"]
        phase["PhaseExecutionService"]
    end
    subgraph infra["Infraestructura"]
        rd["OpenXmlWorkbookReader"]
        wr["OpenXmlWorkbookWriter<br/>WorkbookBackup · SheetEditor<br/>WriteVerifier · AtomicFileReplacement"]
        pdfb["PdfReportBuilder"]
        db["EF Core / SQLite local"]
    end
    base[("BASE .xlsx")]
    plan[("PLANILLA .xlsx")]
    out[("Carpeta de salida .pdf")]
    vm --> calc
    vm --> pdoc
    vm --> pfiles
    vm --> fp
    vm --> rec
    vm --> phase
    vm --> disc
    probe --> pol
    calc --> map
    calc --> amt
    pdoc --> map
    vm --> rd
    vm --> wr
    rd --> base
    rd --> plan
    wr --> plan
    pfiles --> pdfb
    pdfb --> out
    rec --> db
    phase --> db
    fp --> db
    disc --> rec
```

| Componente | Responsabilidad | Código |
|---|---|---|
| `ExecutionViewModel` (parciales Run, RunSheet, RunPdf, RunPdfFiles, RunBatch) | Orquesta las fases 1–3, pide confirmación, atiende los puntos de control de pausa y cancelación | `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:191-296`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:30`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:61` |
| `StartReadinessProbe` | Comprobación previa al play: insumos que se pueden escribir y filas de póliza ya llenas | `src/FonPrebel/Infrastructure/Excel/StartReadinessProbe.cs:29-45` |
| `PlanillaFillCalculator` | Calcula el plan de llenado (cuotas, totales, combinaciones, grupos intactos) sin abrir archivos | `src/FonPrebel/Application/Services/PlanillaFillCalculator.cs:31-113` |
| `PlanillaPolicyCells` | Cuenta filas de póliza que ya traen importe en las dos columnas que se llenan | `src/FonPrebel/Application/Services/PlanillaPolicyCells.cs:22-74` |
| `ExcelColumnMap` | Resuelve columnas por nombre de encabezado, sin tildes ni mayúsculas | `src/FonPrebel/Application/Validation/ExcelColumnMap.cs:24-122` |
| `AmountText` | Único lugar que decide qué texto es un importe y cuánto vale | `src/FonPrebel/Application/Services/AmountText.cs:41-103` |
| `OpenXmlWorkbookReader` / `OpenXmlWorkbookWriter` | Lee hojas y aplica el plan con respaldo, temporal, verificación y reemplazo atómico | `src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriter.cs:40-82` |
| `WorkbookBackup` | Copia obligatoria y verificada del libro antes de escribir | `src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs:27-130` |
| `OpenXmlWorkbookSheetEditor` | Escribe valores, fórmulas de total y combinaciones sólo en las celdas del plan | `src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookSheetEditor.cs:30-97` |
| `OpenXmlWorkbookWriteVerifier` | Relee el temporal y comprueba lo planeado y que nada más cambió | `src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriteVerifier.cs:51-76` |
| `PdfReportDocuments` / `PdfReportGrouping` / `PdfReportLayout` | Arman el documento por jubilado desde la hoja escrita; agrupan y dan formato | `src/FonPrebel/Application/Services/PdfReportDocuments.cs:115`; `src/FonPrebel/Application/Services/PdfReportGrouping.cs:30`; `src/FonPrebel/Application/Services/PdfReportLayout.cs:72` |
| `PdfReportFiles` | Guarda el PDF ya cifrado como `{cédula}.pdf`; un fallo no detiene a los demás | `src/FonPrebel/Application/Services/PdfReportFiles.cs:59-102` |
| `PdfReportBuilder` | Genera el PDF con PdfSharpCore y lo cifra con la cédula | `src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:39-104`; `src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:252-262` |
| `InputFingerprintService` / `FileFingerprintReader` | Registra y compara las huellas SHA-256 de los archivos de entrada | `src/FonPrebel/Application/Services/InputFingerprintService.cs:43`; `src/FonPrebel/Application/Services/FileFingerprintReader.cs:20-58` |
| `BatchDiscardService` | Al cancelar: mueve PDFs a descartados y restaura la PLANILLA desde el respaldo de la corrida | `src/FonPrebel/Application/Services/BatchDiscardService.cs:55-72`; `src/FonPrebel/Application/Services/BatchDiscardService.cs:181-229` |
| `BatchRecipientService` | Registra jubilados del lote y guarda el `PdfStatus` de cada uno | `src/FonPrebel/Application/Services/BatchRecipientService.cs:40`; `src/FonPrebel/Application/Services/BatchRecipientService.cs:112` |
| `PhaseExecutionService` | Valida y registra estado y horas de cada fase | `src/FonPrebel/Application/Services/PhaseExecutionService.cs:34`; `src/FonPrebel/Application/Services/PhaseExecutionService.cs:54` |
| `PhaseSubprocess` / `SubprocessCatalog` | Nombra los subprocesos de las fases 2 (8) y 3 (5) | `src/FonPrebel/Application/Execution/PhaseSubprocess.cs:22-36`; `src/FonPrebel/Application/Execution/SubprocessCatalog.cs:22-35` |

## Dependencias externas

- **Libros `.xlsx` locales**: la BASE se lee; la PLANILLA se lee y se escribe en su misma ruta (`src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriter.cs:40-82`). Los `.xlsx` son dependencias del sistema operativo, no de un servicio. Ver [contenedores](../../architecture/c4-containers.md).
- **Disco local del equipo**: carpeta `Respaldo` junto al libro (`src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs:27,43`), temporales junto al original (`src/FonPrebel/Infrastructure/Excel/AtomicFileReplacement.cs:25-31`) y carpeta de salida configurada (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:74`).
- **Base local SQLite** vía EF Core: huellas, punto de restauración y estado de cada PDF (`src/FonPrebel/Infrastructure/Database/AppDbContext.cs:30`; ver [lotes — datos](../lotes/data.md)).
- **Librerías**: `DocumentFormat.OpenXml` (Excel) y `PdfSharpCore` (PDF), ambas dentro de `FonPrebel.exe` (ver [contenedores](../../architecture/c4-containers.md)).

## Depende de / lo usan

- **Usa**: las rutas y hojas configuradas `Inputs.ConsolidadoPath`, `Inputs.PlanillaPath`, `Inputs.ConsolidadoSheet`, `Inputs.PlanillaSheet` y `Output.Folder` (`src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:22-37`), documentadas en [configuración](../../operations/config.md).
- **Usa**: el registro del lote, sus ejecuciones y fases (`IBatchService`, `IBatchStore`, `IPhaseExecutionService`) — detalle en [lotes — flujos](../lotes/flows.md).
- **Lo usan**: [correo](../correo/README.md), que sólo envía a jubilados con `PdfStatus.GENERADO` y PDF usable (`src/FonPrebel/Application/Services/EmailSendingService.Recipients.cs:128`; `src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:41`).
- **Datos que produce y su clasificación**: [clasificación de datos](../../security/data-classification.md) (importes, cédulas, PDF cifrado con contraseña, respaldo sin cifrar).

## Hallazgos de alcance

- El **libro `.xlsx` no tiene campo de estado**: el código rastrea estados en la base (fase, lote, `PdfStatus` por jubilado). Ver [estados](states.md).
- El papel `PolicySource` está definido en `InputFileRole` (`src/FonPrebel/Domain/ValueObjects/InputFileRole.cs:16`) pero la corrida sólo captura `Consolidated` y `AnalystFile` (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:135-140`).

## Open questions

- Si la generación de PDF (fase 3) debe considerarse capacidad propia o parte de `planilla`: aquí se documenta como parte de `planilla` porque su único insumo es la PLANILLA escrita (`ExecutionViewModel.RunPdf.cs:88-95`); confirmarlo con el dueño del producto — `TBD (owner: TBD)`.
- Si `PolicySource` debe capturarse en alguna corrida: hoy está definido y no se usa en producción — `TBD (owner: TBD)` (`src/FonPrebel/Domain/ValueObjects/InputFileRole.cs:16`; `src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:138-139`).

## Ver también

[Datos](data.md) · [Estados](states.md) · [Flujos](flows.md) · [Contenedores](../../architecture/c4-containers.md) · [Configuración](../../operations/config.md) · [Errores](../../operations/errors.md) · [Clasificación de datos](../../security/data-classification.md)
