---
title: Runbook — lote atascado en ejecución (corrida interrumpida)
owner: TBD
sources:
  - src/FonPrebel/Application/Services/InterruptedExecutionService.cs
  - src/FonPrebel/Application/Services/BatchResumeService.cs
  - src/FonPrebel/Application/Services/BatchDiscardService.cs
  - src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs
  - src/FonPrebel/Application/Interfaces/BatchStatusRules.cs
  - src/FonPrebel/Application/Interfaces/BatchOutcome.cs
  - src/FonPrebel/Application/Interfaces/IBatchDiscardService.cs
  - src/FonPrebel/Application/Interfaces/IInputFingerprintService.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/InterruptedNotices.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/DiscardNotices.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Recovery.cs
  - src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Discard.cs
  - tests/FonPrebel.Tests/Presentation/StaleExecutionTests.cs
  - tests/FonPrebel.Tests/Presentation/InterruptedCancelRestoreTests.cs
  - tests/FonPrebel.Tests/Batches/BatchResumeTests.cs
verified: 07804d0
status: current
---

# Lote atascado en ejecución (corrida interrumpida)

**Síntomas.** En la pantalla **Ejecución** aparece la tarjeta `Una corrida quedó a medias.` con el detalle `El lote {código} quedó marcado como «En ejecución» y el proceso que lo estaba corriendo ya no está. … Reanuda para validar los dos archivos y dejar el lote listo, o cancela para descartarlo.`; el botón de iniciar queda bloqueado con `El lote {código} quedó en ejecución sin ningún proceso vivo: elige Reanudar o Cancelar el lote antes de iniciar otra corrida.` (`src/FonPrebel/Presentation/ViewModels/Execution/InterruptedNotices.cs:17-49`). En `ejecucion.log` queda el aviso `Lote {Codigo}: la ejecución {Ejecucion} quedó en EJECUTANDO y ningún proceso la está ejecutando…` (`src/FonPrebel/Application/Services/InterruptedExecutionService.cs:82-92`).

Se detecta cuando hay un lote activo no terminal, su última ejecución quedó en estado `EJECUTANDO` y ningún proceso vivo de esta sesión la registra (`src/FonPrebel/Application/Services/InterruptedExecutionService.cs:63-78`; `src/FonPrebel/Application/Interfaces/BatchStatusRules.cs:9-26`).

**Impacto.** La pantalla queda bloqueada hasta resolver el lote: el play no vuelve a habilitarse mientras la corrida interrumpida siga sin resolver (`src/FonPrebel/Presentation/ViewModels/Execution/InterruptedNotices.cs:43-49`). Las fases que ya se completaron se conservan si se reanuda, y los archivos de la corrida pueden haberse quedado a medio proceso (por ejemplo, la PLANILLA pudo escribirse o no; los PDFs generados pueden existir) (`src/FonPrebel/Application/Services/InterruptedExecutionService.cs:24-33`; `src/FonPrebel/Application/Services/BatchDiscardService.cs:16-25`). No hace falta editar SQLite a mano: la pantalla ofrece las dos salidas (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Recovery.cs:10-27`).

## Verificar

1. **Pantalla Ejecución.** Leer el detalle de la tarjeta: nombra el lote y dice en qué fase se detuvo y si estaba en curso o no llegó a empezar (`src/FonPrebel/Presentation/ViewModels/Execution/InterruptedNotices.cs:33-45`). Las dos acciones ofrecidas son **Reanudar** y **Cancelar el lote** (`src/FonPrebel/Presentation/ViewModels/Execution/InterruptedNotices.cs:20-30`).

2. **Pantalla Logs → `ejecucion.log` del día.** Buscar el código de lote. Frases útiles:

   | Frase / resultado | Significado | Fuente |
   |---|---|---|
   | `Lote {Codigo}: la ejecución {Ejecucion} quedó en EJECUTANDO y ningún proceso la está ejecutando…` | Detección de la corrida interrumpida y fase donde se detuvo | `src/FonPrebel/Application/Services/InterruptedExecutionService.cs:82-92` |
   | `No hay ninguna ejecución interrumpida para validar: no se reanuda nada` | `Reanudar` no encontró ejecución recuperable | `src/FonPrebel/Application/Services/BatchResumeService.cs:53-66` |
   | `Lote {Codigo} validado: las {Archivos} huellas de entrada coinciden…` | La validación de recuperación pasó y el lote quedó `LISTO_PARA_REANUDAR` | `src/FonPrebel/Application/Services/BatchResumeService.cs:112-141` |
   | `Reanudación bloqueada para el lote {Codigo}: {Motivo}` | La validación pausó el lote por inconsistencia | `src/FonPrebel/Application/Services/BatchResumeService.cs:179-191` |
   | `Lote {Codigo} descartado: … restauración {Restauracion}…` y `Lote {Codigo} descartado con un pendiente: {Motivo}` | Resultado del descarte de archivos y base | `src/FonPrebel/Application/Services/BatchDiscardService.cs:295-307` |

3. **Si se va a reanudar, comprobar los insumos.** La reanudación verifica las huellas registradas de los archivos de entrada: contenido, tamaño y fecha; un archivo modificado o no disponible no es una coincidencia (`src/FonPrebel/Application/Interfaces/IInputFingerprintService.cs:8-58`). Si la ejecución no tiene huellas registradas, la validación pausa el lote (`src/FonPrebel/Application/Services/BatchResumeService.cs:147-157`).

## Corregir

Elegir una de las dos salidas de la pantalla (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Recovery.cs:10-27`):

### Opción A — Reanudar validando las huellas

1. Dejar los archivos de entrada tal como estaban cuando se interrumpió la corrida. Pulsar **Reanudar**.
2. El servicio pasa el lote a `VALIDANDO_RECUPERACION`, compara las huellas registradas y, si todas coinciden, lo deja en `LISTO_PARA_REANUDAR` (`src/FonPrebel/Application/Services/BatchResumeService.cs:69-141`).
3. Si algún archivo cambió, falta, no se puede leer o no hay huellas, el lote queda en `PAUSADO_POR_INCONSISTENCIA` con el motivo en el resultado y en la bitácora (`src/FonPrebel/Application/Services/BatchResumeService.cs:102-108,147-209`; `src/FonPrebel/Application/Interfaces/BatchStatusRules.cs:20-26`). La validación no reescribe ni restaura los insumos (`src/FonPrebel/Application/Services/BatchResumeService.cs:160-163`).
4. Si queda pausado por inconsistencia: reponer los insumos con el contenido original o elegir la opción B. El lote `PAUSADO_POR_INCONSISTENCIA` sigue siendo recuperable (`src/FonPrebel/Application/Interfaces/BatchStatusRules.cs:20-26`).

### Opción B — Cancelar el lote y descartar lo generado

1. Pulsar **Cancelar el lote**. El modal se titula `Cancelar la corrida interrumpida` y los botones dicen `Sí, descartar el lote` y `No, dejarlo`; cerrar o rechazar no cambia nada (`src/FonPrebel/Presentation/ViewModels/Execution/InterruptedNotices.cs:52-78`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Recovery.cs:170-175`; `tests/FonPrebel.Tests/Presentation/StaleExecutionTests.cs:216-248`).
2. Al confirmar, la fase donde se detuvo se cierra como `CANCELADA` con el código `CANCELADO_POR_ANALISTA`, y la ejecución y el lote quedan en `CANCELADO_POR_ANALISTA` (`src/FonPrebel/Application/Services/InterruptedExecutionService.cs:31-38,95-140`). Ese estado es terminal y descarta el lote: no se reanuda, no se reprocesa y no se le envían correos (`src/FonPrebel/Application/Interfaces/BatchStatusRules.cs:13-31`).
3. Después del cierre, el descarte mueve los PDFs ya generados a la carpeta de descartados en una subcarpeta con el código del lote, los marca `DESCARTADO` en la base con su ruta nueva, guarda una copia de evidencia de la PLANILLA escrita con fecha y hora, y devuelve la PLANILLA a su ruta original desde el respaldo verificado de esa corrida (`src/FonPrebel/Application/Services/BatchDiscardService.cs:52-80,88-175,181-261`).
4. Si la corrida no llegó a escribir la PLANILLA, no hay respaldo y se informa que no hay nada que restaurar; el original nunca se tocó (`src/FonPrebel/Application/Services/BatchDiscardService.cs:187-195`; `src/FonPrebel/Presentation/ViewModels/Execution/DiscardNotices.cs:31-32`). El consolidado BASE no se toca nunca (`src/FonPrebel/Application/Services/BatchDiscardService.cs:22-25`).
5. La carpeta de descartados se resuelve en este orden: la configurada en `Output.DiscardedFolder`, si no `Descartados` dentro de la carpeta de salida y, si tampoco hay, dentro de la carpeta local de la aplicación (`%LOCALAPPDATA%\FonPrebel\Descartados`) (`src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs:14-27`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Discard.cs:85-91`).
6. Lo que no se pudo mover o restaurar vuelve como pendiente y la pantalla lo dice con `Quedó pendiente: …`; no se informa como éxito (`src/FonPrebel/Application/Services/BatchDiscardService.cs:95-307`; `src/FonPrebel/Presentation/ViewModels/Execution/DiscardNotices.cs:35-65`; `src/FonPrebel/Application/Interfaces/IBatchDiscardService.cs:53-65`).

Si la cancelación no se pudo guardar, la pantalla lo dice (`No se pudo cancelar la corrida interrumpida del lote {código}: {motivo}. El lote sigue marcado como en ejecución.`) y no se mueve ningún archivo: el descarte corre sólo si la cancelación se guardó (`src/FonPrebel/Presentation/ViewModels/Execution/InterruptedNotices.cs:86-96`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Recovery.cs:95-116`).

El flujo completo de fases y estados está en [lotes — flujos](../../features/lotes/flows.md) y [lotes — estados](../../features/lotes/states.md).

## Escalar

A quién, por qué canal y con qué tiempo de respuesta: `TBD (owner: TBD)`. Adjuntar: código de lote y ejecución, fase donde se detuvo, si se eligió reanudar o cancelar, resultado y motivos mostrados, y las líneas de `ejecucion.log` y `errores.log` del día (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:36-54,97-108`; `src/FonPrebel/Infrastructure/Logging/FonPrebelLogging.cs:45-47,65-78`).

## Open questions

- A quién se escala una corrida interrumpida repetida o un descarte con pendientes, y en qué plazo — `TBD (owner: TBD)`.
- Política de reintento o limpieza manual para una PLANILLA que no se pudo restaurar (`BatchDiscardRestore.Failed`) — `TBD (owner: TBD)`; el código reporta el problema y deja la copia de evidencia en la carpeta de descartados (`src/FonPrebel/Application/Services/BatchDiscardService.cs:199-227`; `src/FonPrebel/Application/Interfaces/IBatchDiscardService.cs:21-30`).
- Retención de la carpeta de descartados y de las copias de evidencia — `TBD (owner: TBD)`; no se encontró limpieza automática en el código (`src/FonPrebel/Application/Services/BatchDiscardService.cs:234-261`).
