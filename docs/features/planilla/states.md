---
title: Feature — planilla — estados
owner: TBD
sources:
  - src/FonPrebel/Domain/Enums/PdfStatus.cs
  - src/FonPrebel/Domain/Entities/BatchRecipient.cs
  - src/FonPrebel/Application/Services/BatchRecipientService.cs
  - src/FonPrebel/Application/Services/BatchDiscardService.cs
  - src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs
  - src/FonPrebel/Application/Services/PdfReportDocuments.cs
  - src/FonPrebel/Application/Services/PdfReportFiles.cs
  - src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs
verified: 07804d0
status: current
---

# Estados — planilla

## Lo que el libro no tiene, y lo que el código sí rastrea

- **El libro `.xlsx` no tiene campo de estado.** Ni la BASE ni la PLANILLA guardan un estado dentro del archivo: la escritura deja valores, fórmulas y combinaciones (`src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookSheetEditor.cs:30-97`) y el único rastro de «esta ejecución escribió la PLANILLA» son dos columnas de `BatchExecution` (`PlanillaPath`, `PlanillaBackupPath`, `src/FonPrebel/Domain/Entities/BatchExecution.cs:37-43`), que habilitan la restauración. Ver [datos](data.md).
- **El estado de las fases 2 y 3** (fase en curso, completada, fallida, cancelada) vive en `PhaseExecution` y pertenece a [lotes — estados](../lotes/states.md); esta capacidad lo escribe por medio de `PhaseExecutionService` (`src/FonPrebel/Application/Services/PhaseExecutionService.cs:34-96`) con los códigos de cierre propios de la fase 2 y 3 (por ejemplo `COLUMNAS`, `ESCRITURA_RECHAZADA`, `SIN_COMPLETAR`, `PDF_INCOMPLETO`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunSheet.cs:67,83,145`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:224`).
- **La huella de entrada no es un estado guardado**: `Matches`, `Modified` y `Unavailable` se calculan al verificar y no se persisten (`src/FonPrebel/Application/Services/InputFingerprintService.cs:152-209`).
- **El único ciclo de vida con estados propios de esta capacidad es `PdfStatus`**, en `BatchRecipient.PdfStatus` (`src/FonPrebel/Domain/Enums/PdfStatus.cs:7-22`; `src/FonPrebel/Domain/Entities/BatchRecipient.cs:22`). El diccionario de esa tabla es de [lotes — datos](../lotes/data.md).

## `PdfStatus` — PDF de un jubilado del lote

```mermaid
stateDiagram-v2
    [*] --> PENDIENTE: RegisterAsync al empezar la fase 3
    PENDIENTE --> GENERADO: PDF cifrado escrito en la carpeta de salida
    PENDIENTE --> FALLIDO: falla la generación o la escritura del PDF
    PENDIENTE --> FALLIDO: jubilado sin documento por dato faltante
    GENERADO --> DESCARTADO: descarte del lote mueve el PDF
    DESCARTADO --> [*]
```

| Desde | Hacia | Disparador | Guarda | Código |
|---|---|---|---|---|
| (sin fila) | `PENDIENTE` | La fase 3 registra a todos los jubilados del lote antes de generar PDFs | El lote existe, hay al menos un jubilado, cada cédula se normaliza y no se repite; un lote vacío o una cédula repetida no registra ninguno | `src/FonPrebel/Application/Services/BatchRecipientService.cs:40-108` (`:84` fija `PdfStatus.PENDIENTE`); llamado desde `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:157-168` |
| `PENDIENTE` | `GENERADO` | El PDF del jubilado se generó y quedó escrito en la carpeta de salida | `file.Saved`: el generador devolvió bytes y `File.WriteAllBytes` terminó sin excepción | `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:86-96`; `src/FonPrebel/Application/Services/PdfReportFiles.cs:59-89` |
| `PENDIENTE` | `FALLIDO` | El jubilado tenía documento y la generación o la escritura falló | `!file.Saved`; el motivo se guarda sin la ruta del archivo | `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:90,103-119`; `src/FonPrebel/Application/Services/PdfReportFiles.cs:96-102` |
| `PENDIENTE` | `FALLIDO` | El jubilado se quedó sin documento porque a una de sus filas le falta un dato que el PDF muestra, o su grupo no trae total | El jubilado está en `documents.WithoutDocument`; el motivo va a la bitácora de incongruencias | `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:176-195`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:103-119`; `src/FonPrebel/Application/Services/PdfReportDocuments.cs:159-175` |
| `GENERADO` | `DESCARTADO` | El analista cancela la corrida y el lote se descarta | `PdfStatus != DESCARTADO` y (`PdfStatus == GENERADO` o hay `PdfPath` y el archivo existe); el PDF se mueve y se guarda la ruta nueva | `src/FonPrebel/Application/Services/BatchDiscardService.cs:86-126,282-285` |
| `DESCARTADO` | — | Ningún camino del código lo saca de `DESCARTADO` | — | `src/FonPrebel/Application/Services/BatchDiscardService.cs:282-285`; `src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:41` |

La guarda de la fila `DESCARTADO` es más amplia que `GENERADO`: también marca un jubilado cuyo `PdfStatus` no es `GENERADO` pero que conserva una ruta de PDF existente en disco (`src/FonPrebel/Application/Services/BatchDiscardService.cs:282-285`).

## Hallazgos

- **La regla «un PDF confirmado nunca se regenera» no la hace cumplir el almacén.** El comentario del enum la declara (`src/FonPrebel/Domain/Enums/PdfStatus.cs:3-4`), pero `UpdatePdfAsync` escribe el estado que recibe sin mirar el anterior (`src/FonPrebel/Infrastructure/Database/BatchRecipientStore.cs:162`) y `UpdatePdfStatusAsync` sólo valida que la cédula no esté vacía y que el estado exista (`src/FonPrebel/Application/Services/BatchRecipientService.cs:112-133`). Para `SendStatus` sí existe una guarda de transición (`CanTransition`, `src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:54`); para `PdfStatus` no hay equivalente y `CanRegeneratePdf` e `IsUsablePdf` son consultas que el código de escritura no usa.
- **`FALLIDO` es terminal en la práctica aunque la política lo declare regenerable.** `RegenerableStatuses` incluye `PENDIENTE` y `FALLIDO` (`src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:27-28`) y existe `ListRegenerablePdfAsync` (`src/FonPrebel/Application/Services/BatchRecipientService.cs:217-235`), pero no hay ningún llamador en producción: la corrida no tiene camino para volver a generar el PDF de un jubilado `FALLIDO`.
- **No se puede reentrar a la fase 3 sobre el mismo lote.** `RegisterAsync` falla con `DuplicateRecipient` ante una cédula repetida (`src/FonPrebel/Application/Services/BatchRecipientService.cs:70-77`) y la fase 3 no salta a los `GENERADO`; la fase 3 termina con `SIN_LOTE`/`DESTINATARIOS` si el registro falla (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdf.cs:132-135,170-176`). En la corrida actual cada lote nace en su propia ejecución (`src/FonPrebel/Presentation/ViewModels/Execution/RunBatchRecorder.cs:107-112`), así que la limitación sólo aparecería con una reanudación que reentre a la fase 3.
- **Un cambio de estado que no se guarda deja al archivo y a la base discrepando.** Si `UpdatePdfStatusAsync` falla, se registra un aviso y la corrida sigue (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.RunPdfFiles.cs:92-100`): el PDF puede estar en la carpeta de salida con `PdfStatus` todavía en `PENDIENTE` y `PdfPath` nulo, y en ese caso el descarte no lo recoge porque la guarda exige `GENERADO` o una ruta guardada (`src/FonPrebel/Application/Services/BatchDiscardService.cs:282-285`).

## Open questions

- Si la reanudación de un lote debe regenerar PDFs `FALLIDO`/`PENDIENTE` (y con qué guarda de estado): hoy no hay camino implementado — `TBD (owner: TBD)`.
- Si un PDF `GENERADO` puede ser degradado por una actualización de estado errónea o por una reanudación futura: el almacén no lo impide — `TBD (owner: TBD)`.
- Qué hacer con un PDF escrito en la carpeta de salida cuyo estado no se pudo guardar en la base — `TBD (owner: TBD)`.

## Ver también

[README](README.md) · [Datos](data.md) · [Flujos](flows.md) · [lotes — estados](../lotes/states.md) · [lotes — datos](../lotes/data.md)
