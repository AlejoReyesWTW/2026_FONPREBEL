---
title: D3 — Diseño de pantallas
owner: TBD
sources:
  - src/FonPrebel/Presentation/**
  - Specs/especificacion-fon-prebel.md
verified: TBD
status: draft
---

# D3 — Diseño de pantallas

> Punto de entrada: [`docs/README.md`](../README.md). Este documento describe **cómo se decidió hacerlo**; los requisitos están en la spec. Queda como documento de diseño de pantallas (el árbol de architecture-docs no tiene un tipo para pantallas) y pendiente de revisar contra el código (`status: draft`).

Estado: las pantallas V1 a V7 están escritas en `Presentation/Views` y funcionan; V5 tiene el marco con
los indicadores que el spec todavía no define, y V8 sigue siendo propuesta a validar. Lo que falta de
cada una se marca en su ficha.
Fuente: `Specs/especificacion-fon-prebel.md` §2.14, §2.17, §2.18, §2.19, §2.20, §2.21, §2.22, Anexo D, Anexo E. Las versiones anteriores están archivadas en `Specs/historico/` con su número.
Stack visual: WPF + **WPF-UI de Lepoco** (Fluent), MVVM con CommunityToolkit.Mvvm, .NET 8. Un único proyecto; las vistas viven en `Presentation/Views`.

## A. Principios visuales (§2.20)

| Regla del spec | Cómo se implementa |
|---|---|
| Fondo blanco | `ApplicationBackgroundBrush`; el tema oscuro opcional cambia sólo el diccionario de recursos |
| Logo grande como marca de agua | `Image` con `Opacity` bajo (≈0.06) detrás del contenido de la ventana principal, `IsHitTestVisible=False`. El logo **no se inventa**: el formato definitivo está pendiente (§2.20, §5.6) |
| Componentes ligeramente transparentes | Tarjetas con `Opacity` ≈0.92 sobre `CardBackgroundFillColorDefaultBrush` |
| Aspecto Fluent | Sólo controles de WPF-UI, nunca `Window`/`Button` crudos cuando existe el equivalente |

Mapa de controles por patrón:

| Patrón | Control WPF-UI |
|---|---|
| Barra lateral de navegación | `NavigationView` con `PaneDisplayMode="Left"` |
| Aviso informativo (config incompleta, fases) | `InfoBar` |
| Modal y confirmaciones | `ContentDialog` |
| Progreso con porcentaje | `ProgressBar` + `TextBlock` |
| Actividad indeterminada | `ProgressRing` |
| Punto de estado de conexión | `Ellipse` de 10 px: verde, rojo o gris |
| Aviso efímero al terminar una fase | `Snackbar` (toast, abajo a la derecha) |
| Campos y validación | `TextBox` + `ProgressRing` de 12 px a la derecha + borde verde/rojo |

## B. Mapa de navegación (§2.19)

Orden obligatorio de la barra lateral:

```text
[logo]
  Ejecución          ← sección por defecto al abrir
  Historial y reportes
  Logs
  Configuración
  Métricas
  Conexiones
  ─────────────
  Inicio de sesión   ← último; deshabilitado hoy
```

## C. Inventario de pantallas

| Id | Nombre | Sección | Propósito | Estado |
|---|---|---|---|---|
| V1 | Ejecución | Ejecución | Operar el lote: iniciar, reanudar, seguir el avance | diseñada |
| V2 | Historial y reportes | Historial y reportes | Consultar lotes anteriores, descargar el informe de un lote y cerrar un lote con la corrida abierta | diseñada |
| V3 | Logs | Logs | Leer `execution.log`, `errors.log` e `inconsistencias.log` sin salir de la app | diseñada |
| V4 | Configuración | Configuración | Editar y validar todos los parámetros | diseñada |
| V5 | Métricas | Métricas | Indicadores acumulados calculados desde SQLite | indicadores definidos (§2.22) |
| V6 | Conexiones | Conexiones | Probar el acceso a los archivos y al correo | diseñada |
| V7 | Inicio de sesión | Inicio de sesión | Placeholder de la etapa final | no funcional a propósito |
| V8 | Seguimiento en vivo | Modal | Detalle por jubilado de las fases 2-4 | propuesta a validar |
| V9 | Alerta crítica | Modal | Detener y explicar un fallo bloqueante | diseñada |
| V10 | Toast de fase | Snackbar | Avisar el fin de cada fase | diseñada |

## D. Fichas

### V1 — Ejecución

**Propósito.** Único lugar donde el analista inicia, reanuda y observa el proceso (§2.18).

**Layout.**
```text
┌──────────────────────────────────────────────────────────┐
│ Lote activo: 2026-11-002    [estado del lote]            │
│                                                          │
│  ①──②──③──④──⑤   ● activa con spinner                   │
│                                                          │
│  General   [██████████░░░░░░░]  42 %                     │
│  Fase 1    [████████████████]  100 %                     │
│  Fase 2    [███████░░░░░░░░░]   38 %                     │
│  Fase 3    [████░░░░░░░░░░░░]   21 %                     │
│  Fase 4    [██░░░░░░░░░░░░░░]   12 %                     │
│                                                          │
│  [ INICIAR ]  [ REANUDAR ]  [ CANCELAR ]                 │
│  ┌─ InfoBar (si falta configuración) ──────────────────┐ │
└──────────────────────────────────────────────────────────┘
```

**Controles y datos.** Indicador de fases con un punto por fase y spinner en la activa (§2.18); barra global y por fase (§2.18); identificador del lote activo (§2.18); las cifras salen de `PhaseExecution.ProcessedCount/TotalCount`, nunca de contadores en memoria.

**Estados.**
- *Vacío*: sin lote activo; INICIAR habilitado sólo si la configuración está completa (V4/F).
- *Cargando*: al abrir, consulta el estado persistido antes de mostrar botones (§2.8 regla 4).
- *En ejecución*: INICIAR deshabilitado, CANCELAR habilitado, barras avanzando.
- *Esperando confirmación*: al terminar la fase 1 y la fase 2, el proceso se detiene y pide confirmación del analista antes de continuar (§3 fases 1 y 2).
- *Lote reanudable*: REANUDAR visible, con el aviso de mismo lote (§2.8 reglas 4 y 5).
- *Error bloqueante*: se abre V9 encima.

**Acciones.** INICIAR (crea lote nuevo y ejecución 1); REANUDAR (crea ejecución n+1 del mismo lote); CANCELAR (deja estado terminal consistente, Anexo F); cada confirmación de fase avanza el proceso.

**Reglas de negocio visibles.** "No es un bot desatendido: un analista opera la aplicación y confirma los pasos entre fases" (§1). Nunca se muestra un correo no confirmado como enviado (§2.18).

### V2 — Historial y reportes

**Propósito.** Consultar lotes anteriores sin tocar el lote activo (§2.8 regla 10) y, desde la fila del lote,
descargar su informe o cerrar un lote cuya corrida quedó abierta (S121).

**Layout.** Tabla maestra de lotes (código, fecha, estado, correos, PDFs) con búsqueda y paginación → panel de
detalle con la lista de `BatchRecipient`: nombre, cédula, correo, estado del correo, tiempo y motivo del fallo.
Cada fila lleva, antes del botón que despliega el detalle, un botón con ícono de Excel y flecha cuyo texto
emergente es «Descargar reporte del lote <código>»; los lotes con la corrida abierta muestran además «Cancelar
lote».

**Estados.** *Vacío* (sin lotes), *sin coincidencias*, *cargando*, *seleccionado*, *error de lectura*.

**Acciones.** Descargar el reporte: genera el informe de la fase 5 en la carpeta del lote con
`INotificationReportService` y abre esa carpeta; si el informe ya está escrito, sólo la abre. Cancelar lote:
pide confirmación, cierra la ejecución y el lote como `CANCELADO_POR_ANALISTA` sin borrar nada y avisa de lo que
hizo.

**Reglas visibles.** Los lotes históricos no se sobrescriben ni se eliminan; se listan los estados pendiente /
enviado / fallido / incierto con etiquetas distintas. Consultar no modifica nada: las dos acciones de la fila son
las únicas que escriben; no hay acción de borrar (§2.8 regla 9).

### V3 — Logs

**Propósito.** Ver las tres bitácoras dentro de la aplicación (§2.17).

**Layout.** Tres paneles lado a lado: `execution.log`, `errors.log` e `inconsistencias.log`. Barra superior con fecha (carpeta `YYYY-MM-DD`), filtro por nivel, búsqueda de texto y botón de refresco. Cada línea muestra fecha/hora, nivel, lote, ejecución, fase y resultado.

**Estados.** *Vacío* (día sin actividad), *cargando*, *error de lectura* (archivo bloqueado), *auto-refresco activo*.

**Reglas visibles.** Los logs nunca están en SQLite y nunca contienen secretos ni datos sensibles (§2.17).

### V4 — Configuración

**Propósito.** Editar y validar los parámetros; es la condición para habilitar INICIAR (§2.9, Anexo D). La tarjeta **Credenciales** se retiró en la versión 0.17 (S35): los datos de acceso que se editan en pantalla son el **Tenant ID** y el **Client ID**, dentro de la tarjeta SharePoint.

**Layout.** Secciones colapsables: Correo · SharePoint · Lectura de la BASE y completado de la PLANILLA DE COBROS · Salida · Intervalos. Cada campo con su etiqueta del spec y **vacío** hasta que exista un valor confirmado.

**Controles.** Correo: servidor, puerto, seguridad, remitente, cuenta, y el proxy (interruptor + campo de texto) dentro de la misma tarjeta. Insumos: la ruta de la BASE y la de la PLANILLA, cada una con el desplegable de su hoja al lado. Salida: la carpeta de PDFs e informe. Intervalos: verificación automática (`2` minutos, único valor que el spec confirma). Los datos de acceso de SharePoint (tenant ID y client ID) son opcionales hasta que TI los entregue.

**Estados.** *Sin configurar* (primera ejecución: aviso de configuración inicial pendiente), *parcial*, *validando* (spinner por campo), *válido* (borde verde), *inválido* (borde rojo y mensaje concreto). El estado *secreto expuesto* de la antigua tarjeta Credenciales se retiró con ella en la versión 0.17 (S35).

**Reglas visibles.** Ningún parámetro aparece con un valor inventado. Cambiar un valor invalida el gate de INICIAR hasta revalidar (Anexo D).

### V5 — Métricas

**Propósito.** Indicadores históricos y acumulados, siempre calculados desde SQLite (§2.22).

**Layout.** Tablero de tarjetas de 244 de ancho por 200 de alto base, filtrables por periodo y por lote: lotes registrados, ejecuciones, destinatarios, **correos** (total de correos confirmados como enviados y demás estados), **PDFs generados** (con fallidos, descartados y pendientes), éxito de los envíos, **éxito de los procesos** (éxitos totales, éxitos parciales, fracasos y detenidos o descartados por el analista, con su porcentaje, numerador y denominador), **fallos por causa** y **tiempo medio por fase**.

**Estado.** Implementada con los indicadores definidos en la versión 0.46 de la spec (§2.22). Cada tarjeta lleva dentro un chevron que se ve abajo al estar cerrada y arriba al abrirse; el detalle se dibuja **dentro** de la tarjeta y, al abrirse, la tarjeta crece hacia abajo sin ensancharse ni mover a las demás. No hay botones «Ver detalle» debajo de las tarjetas: el chevron anuncia con su nombre accesible si abre o cierra el detalle de su tarjeta. Los indicadores se filtran **por periodo y por lote** y cada línea del detalle está redactada en palabras. La tarjeta «Comparación entre periodos» se eliminó (§2.22). Pendiente: los gráficos (§5.6).

### V6 — Conexiones

**Propósito.** Probar la infraestructura antes de arrancar (§2.14).

**Layout.** Dos tarjetas: *Archivos alojados en: local* (o *…: SharePoint*) y *Correo*, cada una con `Comprobar conexión`, su punto de estado y su mini-log. Abajo, el estado del rechequeo automático.

**Estados.** Verde (responde), rojo (no responde), gris (todavía sin comprobar) y *comprobando*. No hay umbral ni clasificación de lentitud: una respuesta lenta se informa como *Responde* (§2.14). Rechequeo automático **cada 2 minutos** en segundo plano, sin congelar la UI.

### V7 — Inicio de sesión

**Propósito.** Reservar el lugar de la etapa final (§2.23).

**Layout.** Pantalla con el logo, campos de usuario y contraseña deshabilitados y un texto visible: módulo de inicio de sesión no habilitado. **No se implementa** hasta que se ordene y exista la base central.

### V8 — Seguimiento en vivo (propuesta a validar)

**Propósito.** Ver el detalle por jubilado de las fases 2, 3 y 4 mientras corren.

**Layout.** Modal con tres columnas — PDF, correo y resultado — y una fila por destinatario, con contadores por estado arriba. Se abre desde V1 y no bloquea el proceso.

**Estado.** La spec lo menciona (§2.22, §5.6) pero **no lo define**; por eso es propuesta. Requiere confirmación del funcional antes de implementarse.

### V9 — Alerta crítica modal (Anexo E)

**Propósito.** Detener el proceso y explicar con precisión qué pasó.

**Estructura obligatoria**, en este orden y con estos rótulos:

```text
┌─ PROCESO DETENIDO — ARCHIVO NO DISPONIBLE ─────────────┐
│  [!] icono de alerta, jerarquía roja/naranja            │
│  Qué ocurrió:            ...                            │
│  Dónde:                  [ruta del archivo]             │
│  Qué estaba haciendo:    [etapa del proceso]            │
│  Por qué se detuvo:      [detalle del error detectado]  │
│  Qué debe hacer:         ...                            │
│  Estado del proceso:     ...                            │
│                          [ Entendido ]  [ Configuración ]│
└────────────────────────────────────────────────────────┘
```

**Regla dura.** Cerrar la alerta **no reanuda** el proceso (Anexo E). Reanudar exige la acción explícita del analista en V1.

### V10 — Toast de fase

Al terminar cada fase, un `Snackbar` abajo a la derecha con el nombre de la fase y el resultado, "si es técnicamente posible" (§2.21).

## E. Validación por campo (Anexo E)

Componente reutilizable `ValidatedField`:

1. Al salir del campo o al cambiar el valor se dispara la validación en segundo plano y aparece un `ProgressRing` de 12 px junto al campo.
2. Al terminar: borde y mensaje **verde** si es válido, **rojo** con el motivo concreto si no lo es. Nunca un "campo inválido" genérico.
3. Cada cambio posterior vuelve a validar: el estado anterior no se conserva.
4. Un campo inválido o vacío obligatorio deshabilita las acciones que dependen de él.

## F. Gate del botón INICIAR (Anexo D)

| Condición | INICIAR |
|---|---|
| Falta cualquier parámetro obligatorio | deshabilitado |
| Hay un parámetro presente pero inválido | deshabilitado |
| Hay un secreto que no se puede descifrar en este perfil | deshabilitado |
| Todo válido, sin lote activo | **habilitado** |
| Ya hay un lote en ejecución | deshabilitado |
| Un valor se invalida durante la edición | se vuelve a deshabilitar |

Aviso literal, en tono suave amarillo/naranja:

> "Completa todos los campos obligatorios de Configuración para habilitar el inicio del proceso."

## G. Pendientes visuales heredados del spec

| Pendiente | Sección | Impacto en la UI |
|---|---|---|
| Nombre y formato del archivo del logo | §2.20, §5.6 | Se usa el PNG del repo; el definitivo no está definido |
| Indicadores, filtros y gráficos de métricas | §2.22, §5.6 | V5 queda como marco con indicadores vacíos |
| Fórmula del progreso general | §2.16, §5.6 | La barra global muestra "pendiente de fórmula" en vez de un porcentaje inventado |
| Detalles visuales de las secciones Historial y reportes y Configuración | §5.6 | Se implementa la estructura propuesta |
| Diseño del PDF | §3 | Afecta B4, no estas pantallas |
| Modal de seguimiento | §2.22 | V8 queda como propuesta a validar |
