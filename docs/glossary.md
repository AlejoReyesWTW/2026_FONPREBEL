---
title: Glosario
owner: TBD
sources:
  - Specs/especificacion-fon-prebel.md
  - src/FonPrebel/Domain/**
  - src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs
  - src/FonPrebel/Application/Interfaces/IConnectionProbe.cs
  - src/FonPrebel/Application/Interfaces/ConnectionProbeStatus.cs
  - src/FonPrebel/Application/Execution/PhaseSubprocess.cs
  - src/FonPrebel/Application/Services/PlanillaPolicyCells.cs
  - src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs
  - src/FonPrebel/Application/Services/OutlookSessionService.cs
  - src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs
  - src/FonPrebel/Infrastructure/Database/Configurations/EmailConfigurationEntityConfiguration.cs
  - src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs
  - src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs
  - src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs
verified: 07804d0
status: current
---

# Glosario

Términos del dominio con su significado exacto en Fon Prebel. Cada uno dice de dónde sale el significado; los
flujos no se explican acá y viven en las features [lotes](features/lotes/README.md),
[planilla](features/planilla/README.md) y [correo](features/correo/README.md).

| Término | Significado | No confundir con | Dónde vive y de dónde sale |
|---|---|---|---|
| Lote | Unidad de trabajo identificable y mensual: agrupa los jubilados y el proceso del periodo. Lleva un código legible, el año y el mes del periodo, el estado, el usuario de Windows que lo abrió y una observación libre. Nunca se borra ni se sobrescribe | Ejecución (un lote puede tener varias) | `Specs/especificacion-fon-prebel.md:393-400`; `Specs/especificacion-fon-prebel.md:427-431`; `src/FonPrebel/Domain/Entities/Batch.cs:3-35` |
| Ejecución | Cada intento de ejecutar o continuar un lote. Reanudar crea una fila nueva del mismo lote, nunca un lote nuevo; guarda estado, horas, punto de control y la ejecución anterior cuando es reanudación | Lote; un lote puede tener varias ejecuciones | `Specs/especificacion-fon-prebel.md:401-404`; `Specs/especificacion-fon-prebel.md:422`; `src/FonPrebel/Domain/Entities/BatchExecution.cs:3-43` |
| Fase | Cada una de las cinco fases del proceso mensual, numeradas 1 a 5, que dejan fila propia con estado, horas, avance y motivo de fallo. Una fila de fase cerrada no se reabre | Subproceso (hay 25 repartidos en las cinco fases) | `Specs/especificacion-fon-prebel.md:405-406`; `Specs/especificacion-fon-prebel.md:1868-1870`; `src/FonPrebel/Domain/ValueObjects/PhaseCatalog.cs:12-22` |
| Subproceso | Cada uno de los 25 pasos lógicos que la corrida cierra uno por uno; todos valen lo mismo dentro de su fase y su cantidad es la de partes del anillo (5/8/5/4/3) | Fase; no es un proceso del sistema operativo | `src/FonPrebel/Application/Execution/PhaseSubprocess.cs:3-48`; `src/FonPrebel/Application/Execution/SubprocessCatalog.cs:11-62` |
| Planilla | La PLANILLA es el **Consolidado 2**: el libro `.xlsx` que el analista llena a mano y en el que la aplicación escribe `CUOTA MENSUAL` y `TOTAL MENSUAL POLIZA` de las filas de póliza, sin tocar ninguna otra celda ni fila. Se configura en `Inputs.PlanillaPath` | Consolidado 1 (la BASE), del que sólo se lee | `Specs/especificacion-fon-prebel.md:49-52`; `Specs/especificacion-fon-prebel.md:768-771`; `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:24-25` |
| Consolidado | Nombre de los dos libros `.xlsx` de trabajo: el **Consolidado 1** es la BASE que arma la operación (se lee y no se modifica) y el **Consolidado 2** es la PLANILLA. La aplicación no arma el consolidado | Planilla (es el Consolidado 2); informe de la fase 5 | `Specs/especificacion-fon-prebel.md:45-52`; `Specs/especificacion-fon-prebel.md:764-771`; `src/FonPrebel/Domain/ValueObjects/InputFileRole.cs:9-13` |
| Póliza / fila de póliza | Fila de la hoja que es de póliza porque la columna `# PÓLIZA` trae un número; si trae texto, la fila es de otro concepto y no se toca | Fila de concepto; la llave del cruce es cédula + número de póliza | `Specs/especificacion-fon-prebel.md:3216-3217`; `Specs/especificacion-fon-prebel.md:1906-1907`; `src/FonPrebel/Application/Services/PlanillaPolicyCells.cs:24-27` |
| Asegurado | La palabra aparece en el nombre del archivo de la BASE (`BASE DE ASEGURADOS CONSOLIDADA TODAS LAS PÓLIZAS_2026`) y en la columna `RIESGO ASEGURADO` de ambos insumos. En el código y en el resto del spec la persona es el **jubilado** o el **asociado**; «riesgo asegurado» se registra cuando difiere y no se usa como llave ni para decidir | Jubilado / asociado (la persona); riesgo asegurado (un dato de la fila) | `Specs/especificacion-fon-prebel.md:764-766`; `Specs/especificacion-fon-prebel.md:3229-3234`; `Specs/especificacion-fon-prebel.md:2414`; `Specs/especificacion-fon-prebel.md:2480` |
| Destinatario | El jubilado dentro de un lote: su cédula normalizada, nombre, correo, estado del PDF y estado del envío. Correo nulo o vacío significa «no notificable» | Jubilado fuera del lote; el destinatario es la fila del lote | `Specs/especificacion-fon-prebel.md:407-409`; `src/FonPrebel/Domain/Entities/BatchRecipient.cs:3-46` |
| Cédula | Documento que identifica al asociado. Se normaliza sin puntos ni espacios para comparar (así `8.123.456` y `8123456` son el mismo jubilado); es la llave del cruce junto con el número de póliza y la contraseña de apertura del PDF (sin puntos). El formato exacto como contraseña está pendiente | Número de póliza; `RIESGO ASEGURADO` | `src/FonPrebel/Domain/ValueObjects/Cedula.cs:3-16`; `Specs/especificacion-fon-prebel.md:1940-1944`; `src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:27-31` |
| Huella de entradas | Identificación del insumo que usó una ejecución: `SHA-256` del contenido más tamaño y fecha del archivo, en 64 caracteres hexadecimales. Al reanudar se recalcula y se compara; si no coincide, la reanudación automática se bloquea y se pide revisión. MD5 y SHA-1 están prohibidos | Punto de control (avance persistido); punto de restauración (ruta del respaldo de la PLANILLA) | `Specs/especificacion-fon-prebel.md:3050-3066`; `src/FonPrebel/Domain/Entities/ExecutionInputFingerprint.cs:3-31` |
| Celda de póliza | Celda de las columnas que el sistema llena (`CUOTA MENSUAL`, `TOTAL MENSUAL POLIZA`) en una fila de póliza. Se considera vacía si no tiene valor o si vale cero, y entonces se completa con el dato de la BASE; con cualquier otro valor es dato del analista y no se sobrescribe. En el código y en el spec el término es «celda de póliza», no «celda de política» | Celda de una fila de concepto (nunca se completa) | `Specs/especificacion-fon-prebel.md:1928-1933`; `Specs/especificacion-fon-prebel.md:3236-3242`; `src/FonPrebel/Application/Services/PlanillaPolicyCells.cs:7-19` |
| Respaldo verificado | Copia completa del libro en la carpeta `Respaldo` junto al original, con fecha y hora en el nombre, verificada contra el original por tamaño y `sha256`. Se crea antes de escribir: si no coincide, la escritura no empieza y el original nunca se tocó | Punto de restauración (es la ruta de este respaldo guardada en la base); evidencia de la corrida (copia de la PLANILLA escrita) | `src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs:8-27`; `Specs/especificacion-fon-prebel.md:1651-1659` |
| Punto de restauración | Las dos rutas que guarda la ejecución para poder deshacer su escritura: la ruta original de la PLANILLA que escribió y la ruta exacta del respaldo que usó. Sin ese dato la restauración sería una adivinanza entre varios respaldos del mismo nombre | Respaldo (el archivo); punto de control (`LastCheckpointAtUtc`) | `src/FonPrebel/Domain/Entities/BatchExecution.cs:33-43`; `src/FonPrebel/Infrastructure/Database/BatchStore.PlanillaRestore.cs:8-21`; `Specs/especificacion-fon-prebel.md:1663-1664` |
| Descartado | Estado de los PDFs de una corrida que el analista canceló: se mueven a la carpeta de descartados en una subcarpeta con el código del lote, quedan `DESCARTADO` y no se envían, ni se regeneran, ni cuentan como PDF válido. El lote queda `CANCELADO_POR_ANALISTA` y no se reanuda | `CANCELADO` (ejecución interrumpida que se cancela al abrir la aplicación); «Detener aquí», que no borra ni mueve nada | `src/FonPrebel/Domain/Enums/PdfStatus.cs:18-22`; `src/FonPrebel/Domain/Enums/BatchStatus.cs:27-35`; `src/FonPrebel/Application/Services/DiscardedFolderPolicy.cs:5-38`; `Specs/especificacion-fon-prebel.md:1644-1671` |
| Tarjeta de correo | La tarjeta «Correo y credenciales» de Configuración y su tabla `EmailConfiguration`: guarda una fila por cada correo que se haya puesto —la trazabilidad de cuántos se configuraron— con una sola fila activa a la vez. La contraseña es el único dato cifrado de la base y se muestra enmascarada | Sesión de Outlook (estado de la sesión, guardado en la misma fila activa) | `src/FonPrebel/Domain/Entities/EmailConfiguration.cs:5-46`; `src/FonPrebel/Presentation/ViewModels/Config/EmailSettingsViewModel.cs:8-25`; `src/FonPrebel/Infrastructure/Database/Configurations/EmailConfigurationEntityConfiguration.cs:8-17` |
| Sesión de Outlook | Estado `ACTIVA` o `CADUCADA` de la sesión de Outlook web en el perfil de Edge de la aplicación, con el momento en que se comprobó; se actualiza en cada comprobación y es lo que dice si hay que ingresar de nuevo. Tras dos intentos fallidos de ingreso se detiene el envío del lote | Conexión del correo (estado verde/rojo/gris de la pantalla Conexiones) | `src/FonPrebel/Domain/Enums/EmailSessionState.cs:3-14`; `src/FonPrebel/Domain/Entities/EmailConfiguration.cs:39-43`; `Specs/especificacion-fon-prebel.md:1802-1811`; `src/FonPrebel/Application/Services/OutlookSessionService.cs:8-14` |
| Conexión | Comprobación de uno de los dos destinos de la pantalla Conexiones —los archivos y el correo—, que informa verde (responde), rojo (no responde) o gris (sin comprobar). No existe estado de lentitud. Se repite sola cada `Connections.AutoCheckMinutes` (valor confirmado: 2) y también a mano | Sesión de Outlook; «conexión» a la base SQLite local | `src/FonPrebel/Application/Interfaces/IConnectionProbe.cs:3-31`; `src/FonPrebel/Application/Interfaces/ConnectionProbeStatus.cs:3-25`; `Specs/especificacion-fon-prebel.md:824-848`; `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:46-47` |

## Open questions

- Términos del dominio que la especificación deja pendientes de nombrar: cuál es el formato de la cédula como
  contraseña del PDF y si el correo la indica (`Specs/especificacion-fon-prebel.md:749-750`); el texto definitivo
  de los conceptos del PDF (`Specs/especificacion-fon-prebel.md:2158-2160`) — `TBD (owner: TBD)`.
- El término «asegurado» no se usa como nombre de la persona en el código ni en el resto del spec: confirmar con
  el negocio si «jubilado», «asociado» o «asegurado» es el nombre preferido — `TBD (owner: TBD)`
  (`Specs/especificacion-fon-prebel.md:764-766`; `Specs/especificacion-fon-prebel.md:3229-3234`).

## Ver también

[Contexto del sistema](architecture/c4-context.md) · [lotes](features/lotes/README.md) ·
[planilla](features/planilla/README.md) · [correo](features/correo/README.md) ·
[Configuración](operations/config.md) · [Clasificación de datos](security/data-classification.md) ·
[ADR 0001](adr/0001-plataforma-net8-y-proyecto-unico.md) · [ADR 0002](adr/0002-modelo-de-datos-sqlite-ef-core.md) ·
[ADR 0003](adr/0003-pantallas-wpf-ui-fluent.md) · [ADR 0004](adr/0004-estados-reanudacion-e-idempotencia.md) ·
[ADR 0005](adr/0005-configuracion-y-credenciales.md)
