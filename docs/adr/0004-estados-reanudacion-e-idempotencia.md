---
title: 0004 — Estados, reanudación con huellas e idempotencia por artefacto
owner: TBD
sources:
  - src/FonPrebel/Domain/Enums/**
  - src/FonPrebel/Domain/ValueObjects/**
  - src/FonPrebel/Application/Services/Batch*.cs
  - src/FonPrebel/Application/Services/PhaseExecutionService.cs
  - src/FonPrebel/Application/Services/InputFingerprintService.cs
  - src/FonPrebel/Application/Services/FileFingerprintReader.cs
  - src/FonPrebel/Application/Services/InterruptedExecutionService.cs
  - src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs
  - src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs
  - src/FonPrebel/Application/Interfaces/BatchStatusRules.cs
  - src/FonPrebel/Infrastructure/Database/Batch*.cs
  - src/FonPrebel/Infrastructure/Database/PhaseExecutionStore.cs
  - src/FonPrebel/Infrastructure/Database/InputFingerprintStore.cs
verified: 07804d0
status: current
---

# 0004. Estados, reanudación con huellas e idempotencia por artefacto

- **Status:** accepted
- **Date:** `TBD (owner: TBD)`
- **Deciders:** `TBD (owner: TBD)`
- **Affects:** [lotes](../features/lotes/README.md), [planilla](../features/planilla/README.md), [correo](../features/correo/README.md)

## Context

Una corrida puede interrumpirse por un cierre inesperado, un apagado, un archivo que desaparece o un insumo que
cambia. El Anexo F fija el comportamiento esperado: recuperar el estado persistido, validar los recursos y **no
reanudar automáticamente** si un insumo cambió (`Specs/especificacion-fon-prebel.md:3030-3037`,
`Specs/especificacion-fon-prebel.md:3108`). El §2.8 agrega las reglas del lote: reanudar no crea un lote nuevo
(`Specs/especificacion-fon-prebel.md:422`), un correo confirmado como enviado no se reenvía
(`Specs/especificacion-fon-prebel.md:423-424`), los registros históricos no se sobrescriben ni se eliminan
(`Specs/especificacion-fon-prebel.md:430-431`) y no se afirma que un correo salió sin la confirmación del
mecanismo de envío (`Specs/especificacion-fon-prebel.md:438-439`). El Anexo F.4 exige además una huella
**SHA-256** por insumo, calculada siempre igual (`Specs/especificacion-fon-prebel.md:3050-3066`).

La cancelación introduce dos artefactos que hay que poder deshacer o conservar sin mentir: la PLANILLA escrita y
los PDFs ya generados (`Specs/especificacion-fon-prebel.md:1598-1613`,
`Specs/especificacion-fon-prebel.md:1644-1671`).

La decisión quedó registrada como **D4** en `docs/diseno/02-modelo-datos.md` («estados y recuperación»; hoy
puntero: [../diseno/02-modelo-datos.md](../diseno/02-modelo-datos.md); texto original en el historial de git,
`07804d0`).

## Decision

- **Estados con los nombres del Anexo F.3, en español y como `TEXT`:** `BatchStatus` con `LISTO`, `EJECUTANDO`,
  `PAUSADO_POR_INCONSISTENCIA`, `VALIDANDO_RECUPERACION`, `LISTO_PARA_REANUDAR`, `COMPLETADO`, `CANCELADO` y el
  añadido `CANCELADO_POR_ANALISTA` para la corrida que el analista cancela
  (`src/FonPrebel/Domain/Enums/BatchStatus.cs:3-35`; `Specs/especificacion-fon-prebel.md:1573-1578`).
- **Qué estado es terminal, recuperable o descartado se decide en un solo lugar**
  (`src/FonPrebel/Application/Interfaces/BatchStatusRules.cs:9-35`).
- **Estados de fase:** `PhaseStatus` con `PENDIENTE`, `EN_EJECUCION`, `ESPERANDO_CONFIRMACION`, `COMPLETADA`,
  `FALLIDA` y `CANCELADA` (`src/FonPrebel/Domain/Enums/PhaseStatus.cs:3-26`); una fila de fase cerrada no se
  reabre (`Specs/especificacion-fon-prebel.md:1868-1870`).
- **Estados por artefacto:** `PdfStatus` (`PENDIENTE`, `GENERADO`, `FALLIDO`, `DESCARTADO`) y `SendStatus`
  (`PENDIENTE`, `ENVIANDO`, `ENVIADO`, `FALLIDO`, `INCIERTO`)
  (`src/FonPrebel/Domain/Enums/PdfStatus.cs:3-22`; `src/FonPrebel/Domain/Enums/SendStatus.cs:3-22`).
- **Qué corresponde hacer con cada estado vive en `RecipientProcessingPolicy`:** qué envíos son reenviables, qué
  PDFs son regenerables, qué PDF es usable, y que un envío confirmado nunca vuelve a `PENDIENTE`
  (`src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:20-61`).
- **Recuperación al abrir:** se busca la última ejecución recuperable, el lote pasa a `VALIDANDO_RECUPERACION`, se
  recalculan y comparan las huellas registradas y el lote queda `PAUSADO_POR_INCONSISTENCIA` si alguna difiere o
  `LISTO_PARA_REANUDAR` si todas coinciden; el servicio **no reanuda** ni reescribe el archivo del analista
  (`src/FonPrebel/Application/Services/BatchResumeService.cs:7-23`;
  `Specs/especificacion-fon-prebel.md:3096-3108`).
- **Huella por insumo y por ejecución:** `ExecutionInputFingerprint` guarda papel, ruta, tamaño, fecha de
  modificación y `Sha256` (`src/FonPrebel/Domain/Entities/ExecutionInputFingerprint.cs:3-31`;
  `Specs/especificacion-fon-prebel.md:3054-3066`).
- **Idempotencia:** lo confirmado no se duplica — un PDF `GENERADO` no se regenera, un envío `ENVIADO` no se
  reenvía y lo temporal incompleto se descarta (`Specs/especificacion-fon-prebel.md:3083-3094`;
  `src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:10-18`).
- **Cancelación y descarte:** al cancelar, la corrida se cierra como cancelada, los PDFs se mueven a la carpeta de
  descartados en una subcarpeta con el código del lote y quedan `DESCARTADO`, la PLANILLA se restaura desde el
  respaldo verificado de esa corrida y el lote queda `CANCELADO_POR_ANALISTA`
  (`Specs/especificacion-fon-prebel.md:1644-1671`; `src/FonPrebel/Application/Services/BatchDiscardService.cs:10-30`;
  `src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs:5-38`).
- **Punto de restauración:** la ejecución guarda la ruta original de la PLANILLA y la ruta exacta del respaldo que
  usó su escritura (`src/FonPrebel/Domain/Entities/BatchExecution.cs:33-43`;
  `src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs:8-21`;
  `Specs/especificacion-fon-prebel.md:1663-1664`).

Las transiciones y el diagrama de cada estado están en [lotes — estados](../features/lotes/states.md) y
[correo — estados](../features/correo/states.md); las secuencias completas, en
[lotes — flujos](../features/lotes/flows.md) y [planilla — flujos](../features/planilla/flows.md).

## Alternatives considered

| Option | Why not |
|---|---|
| Reanudar automáticamente al abrir la aplicación | El Anexo F deja el lote en `LISTO_PARA_REANUDAR` y la reanudación sólo ocurre cuando el analista la ejecuta; ante un insumo modificado se bloquea y se pide revisión (`Specs/especificacion-fon-prebel.md:3035`; `Specs/especificacion-fon-prebel.md:3108`; `src/FonPrebel/Application/Services/BatchResumeService.cs:19-22`) |
| Calcular la huella con MD5 o SHA-1 | Prohibidos en la especificación: se pueden fabricar dos archivos distintos con la misma huella y la comprobación dejaría de significar algo (`Specs/especificacion-fon-prebel.md:3054-3058`) |
| Informar como enviado un resultado incierto | La regla 12 del §2.8 lo prohíbe: sin confirmación del mecanismo de envío no se afirma que el correo salió (`Specs/especificacion-fon-prebel.md:438-439`; `src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:57-61`) |
| No tener un estado intermedio `ENVIANDO` | Sin él, un corte de energía a mitad de envío no se distingue de «todavía no se intentó» (D4; `src/FonPrebel/Domain/Enums/SendStatus.cs:12-13`) |
| Guardar la confirmación de cada destinatario en un lote de filas en vez de una fila por transacción | Una caída perdería el trabajo de toda la tanda; con una confirmación corta por destinatario se pierde como máximo el trabajo de uno (D4 §6; `Specs/especificacion-fon-prebel.md:1823-1826`) |
| Restaurar la PLANILLA «adivinando» entre varios respaldos del mismo nombre | Por eso la ejecución guarda la ruta exacta del respaldo que usó, no sólo la carpeta (`Specs/especificacion-fon-prebel.md:1663-1664`; `src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs:17-21`) |

El resto de las decisiones de estado (por ejemplo, el nombre de `ESPERANDO_CONFIRMACION`, que el diseño registró
como propuesta) no tiene una alternativa formal registrada: `TBD (owner: TBD)`.

## Consequences

- **Good:** una interrupción no obliga a empezar de cero y no duplica lo ya confirmado
  (`Specs/especificacion-fon-prebel.md:3140-3149`).
- **Good:** la restauración de la PLANILLA tras cancelar es reproducible, porque la ejecución guarda la ruta del
  respaldo exacto que usó (`src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs:17-21`).
- **Bad:** un envío `INCIERTO` queda para revisión y no se reprocesa solo, porque la política de reintentos sigue
  pendiente (`src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:15-18`).
- **Bad:** una huella que no coincide bloquea la reanudación completa del lote: es una incongruencia de datos y no
  una falla de la aplicación, así que no se resuelve reintentando
  (`Specs/especificacion-fon-prebel.md:3065-3069`).
- **Bad:** «Detener aquí» deja la PLANILLA como quedó escrita y los PDFs donde están: el analista asume que esa
  corrida queda como evidencia, no deshecha (`Specs/especificacion-fon-prebel.md:1605-1608`).
- **Follow-ups:** definir la política de reintentos para `FALLIDO` e `INCIERTO` y el uso de `SendAttemptCount`
  (`src/FonPrebel/Application/Services/RecipientProcessingPolicy.cs:15-18`;
  `src/FonPrebel/Domain/Entities/BatchRecipient.cs:30-31`).

## Open questions

- Estados exactos de lote, ejecución, fase y destinatario que confirme el funcional — `TBD (owner: TBD)`
  (`Specs/especificacion-fon-prebel.md:2181`).
- Política de reintentos para envíos `FALLIDO` e `INCIERTO`, y cuántos intentos admite `SendAttemptCount` —
  `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:2165-2177`).
- Formato definitivo del identificador de lote (`Batch.Code`) — `TBD (owner: TBD)`
  (`Specs/especificacion-fon-prebel.md:416-418`).
- ¿Se captura alguna vez el papel `PolicySource` de `InputFileRole`, que el dominio declara y ninguna corrida
  registra? — `TBD (owner: TBD)` (`src/FonPrebel/Domain/ValueObjects/InputFileRole.cs:15-16`).

## Ver también

[lotes — estados](../features/lotes/states.md) · [lotes — flujos](../features/lotes/flows.md) ·
[planilla — flujos](../features/planilla/flows.md) · [correo — estados](../features/correo/states.md) ·
[Configuración](../operations/config.md) · [Errores y bitácoras](../operations/errors.md) ·
[0002 — Modelo de datos](0002-modelo-de-datos-sqlite-ef-core.md) ·
[0003 — Pantallas](0003-pantallas-wpf-ui-fluent.md) · [Glosario](../glossary.md)
