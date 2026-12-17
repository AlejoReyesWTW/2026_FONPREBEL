---
title: 0003 — Pantallas: WPF con WPF-UI Fluent y siete secciones en el orden del spec
owner: TBD
sources:
  - src/FonPrebel/Presentation/**
  - src/FonPrebel/Assets/**
  - src/FonPrebel/App.xaml
  - src/FonPrebel/App.xaml.cs
verified: 07804d0
status: current
---

# 0003. Pantallas: WPF con WPF-UI Fluent y siete secciones en el orden del spec

- **Status:** accepted
- **Date:** `TBD (owner: TBD)`
- **Deciders:** `TBD (owner: TBD)`
- **Affects:** [lotes](../features/lotes/README.md) (Ejecución, Historial y reportes, Logs, Métricas), [planilla](../features/planilla/README.md) y [correo](../features/correo/README.md) (Configuración, Conexiones)

## Context

La especificación exige WPF con WPF-UI de Lepoco, «sin forks ni paquetes de terceros con nombre parecido»
(`Specs/especificacion-fon-prebel.md:86-91`), una interfaz dividida en secciones con navegación lateral
(`Specs/especificacion-fon-prebel.md:1011-1034`) y un estilo visual concreto: fondo blanco, el logo de la empresa
como marca de agua grande, componentes ligeramente transparentes y, deseable, tema claro y oscuro
(`Specs/especificacion-fon-prebel.md:1036-1044`). El logo lo entrega el analista, viaja dentro del ejecutable y no
se puede inventar ni sustituir (`Specs/especificacion-fon-prebel.md:1045-1051`).

Al construir la ventana aparecieron dos restricciones del control de navegación de WPF-UI 4.3.0 que condicionaron
el diseño: `NavigationView` **rechaza contenido hijo** (error MC3028) y su `SelectedItem` tiene el setter
inaccesible. Ambas quedaron registradas como hallazgos de la construcción en D3
(`docs/diseno/03-pantallas.md`, hoy puntero: [../diseno/03-pantallas.md](../diseno/03-pantallas.md); texto original
en el historial de git, `07804d0`).

## Decision

- **Ventana y aspecto:** `ui:FluentWindow` de WPF-UI con diccionario de tema claro
  (`src/FonPrebel/App.xaml:8`), barra de título propia con los botones de modo compacto y de tema
  (`src/FonPrebel/Presentation/Views/MainWindow.xaml:1-60`). Sólo se usan controles de WPF-UI donde existe el
  equivalente (`Specs/especificacion-fon-prebel.md:86-91`).
- **Armazón de la ventana:** un `Grid` de dos columnas y dos filas —barra de título arriba, `ui:NavigationView` a
  la izquierda, `ContentControl` con la sección activa a la derecha y el logo como marca de agua detrás del
  contenido— (`src/FonPrebel/Presentation/Views/MainWindow.xaml:18-26,64-79`).
- **Navegación:** las siete secciones viven en un registro único, en el orden del spec, con «Inicio de sesión» al
  pie y deshabilitada (`src/FonPrebel/Presentation/Navigation/SectionCatalog.cs:3-25`;
  `Specs/especificacion-fon-prebel.md:1017-1031`). La sección por defecto es Ejecución
  (`src/FonPrebel/Presentation/Navigation/SectionCatalog.cs:9-10`).
- **Secciones:** una vista por sección en `src/FonPrebel/Presentation/Views` (Ejecución, Historial y reportes,
  Logs, Configuración, Métricas, Conexiones) más un marcador deliberado en Inicio de sesión
  (`src/FonPrebel/Presentation/Views/LoginView.xaml:14-17`). Los modales y confirmaciones viven en
  `src/FonPrebel/Presentation/Dialogs`.
- **Logo:** se registra como `Resource` y `EmbeddedResource` para que viaje dentro del ejecutable
  (`src/FonPrebel/FonPrebel.csproj:34-37`).
- **Notificaciones:** el §2.21 pide una notificación flotante al terminar cada fase
  (`Specs/especificacion-fon-prebel.md:1053-1059`); no se encontró ningún `Snackbar` ni `Toast` en
  `src/FonPrebel`, así que esa notificación no forma parte de lo construido (ver Open questions).
- **Estado de conexión:** el punto de estado sólo informa verde, rojo o gris; no hay estado de lentitud
  (`src/FonPrebel/Application/Interfaces/ConnectionProbeStatus.cs:3-25`;
  `Specs/especificacion-fon-prebel.md:2223-2225`).

El inventario de pantallas y sus componentes por sección está en
[Contenedores](../architecture/c4-containers.md), [lotes](../features/lotes/README.md),
[planilla](../features/planilla/README.md) y [correo](../features/correo/README.md); este ADR sólo registra la
decisión de cómo se construye la interfaz.

## Alternatives considered

| Option | Why not |
|---|---|
| Controles crudos de WPF (`Window`, `Button`) donde ya existe el equivalente de WPF-UI | La decisión registrada (D3) es usar sólo controles de WPF-UI para no perder el aspecto Fluent; el spec exige WPF-UI y no admite forks ni paquetes parecidos (`Specs/especificacion-fon-prebel.md:86-91`) |
| Poner la sección activa como contenido hijo del `NavigationView` | El control lo rechaza con el error MC3028 en WPF-UI 4.3.0; por eso la ventana es un `Grid` de dos columnas con `ContentControl` aparte (hallazgo registrado en `docs/diseno/03-pantallas.md` en `07804d0`; `src/FonPrebel/Presentation/Views/MainWindow.xaml:18-26,64-79`) |
| Punto de estado amarillo para una conexión lenta | Retirado en la versión 0.17: la pantalla ya no lo muestra y la conexión sólo informa verde, rojo o gris (`Specs/especificacion-fon-prebel.md:2223-2225`; `src/FonPrebel/Application/Interfaces/ConnectionProbeStatus.cs:3-12`) |
| Resaltar la sección inicial asignando `NavigationView.SelectedItem` | Su setter es inaccesible en WPF-UI 4.3.0 (hallazgo registrado en `docs/diseno/03-pantallas.md` en `07804d0`); el código resalta el ítem por otra vía |

El resto de las decisiones visuales (rejilla, tipografías, animaciones) no tiene una alternativa registrada:
`TBD (owner: TBD)`.

## Consequences

- **Good:** el orden y los títulos de la navegación no pueden desincronizarse entre la vista y el modelo, porque
  salen de un solo registro (`src/FonPrebel/Presentation/Navigation/SectionCatalog.cs:3-6`).
- **Good:** el logo viaja dentro del ejecutable y no depende de un archivo externo
  (`src/FonPrebel/FonPrebel.csproj:34-37`).
- **Bad:** las limitaciones de WPF-UI 4.3.0 obligan a resolver por código lo que el control no ofrece (contenido
  hijo, `SelectedItem`), lo que ata la ventana a esa versión (hallazgos registrados en `docs/diseno/03-pantallas.md`
  en `07804d0`).
- **Bad:** la sección Inicio de sesión está construida como marcador deshabilitado a propósito; la pantalla de
  acceso pertenece a una etapa posterior (ver [Autenticación y autorización](../security/auth.md)).
- **Follow-ups:** definir los indicadores definitivos de la sección Métricas
  (`Specs/especificacion-fon-prebel.md:2226-2229`); resolver la fórmula del progreso general
  (`Specs/especificacion-fon-prebel.md:2230`).

## Open questions

- Indicadores, filtros y gráficos definitivos de la sección Métricas — `TBD (owner: TBD)`
  (`Specs/especificacion-fon-prebel.md:2226-2229`).
- Fórmula del progreso general de la corrida — `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:2230`).
- Nombre y formato definitivos del archivo del logo (`Specs/especificacion-fon-prebel.md:1051`); hoy el recurso
  registrado es `src/FonPrebel/Assets/LogoFonprebelSinFondo.png` (`src/FonPrebel/FonPrebel.csproj:34-37`) —
  `TBD (owner: TBD)`.
- El seguimiento en vivo por jubilado figuraba en el diseño de pantallas como propuesta a validar
  (`docs/diseno/03-pantallas.md` en `07804d0`) y no hay ninguna vista que lo implemente en
  `src/FonPrebel/Presentation/Views` — `TBD (owner: TBD)`.
- Detalles visuales finales de las secciones Historial y reportes y Configuración — `TBD (owner: TBD)`
  (`Specs/especificacion-fon-prebel.md:2231-2232`).
- La notificación flotante al terminar cada fase que pide el §2.21 no está construida (no hay `Snackbar` ni
  `Toast` en `src/FonPrebel`): si se implementa y con qué control — `TBD (owner: TBD)`
  (`Specs/especificacion-fon-prebel.md:1053-1059`).

## Ver también

[Contenedores](../architecture/c4-containers.md) · [Requisitos no funcionales](../architecture/nfr.md) ·
[Configuración](../operations/config.md) · [Autenticación y autorización](../security/auth.md) ·
[0001 — Plataforma y proyecto único](0001-plataforma-net8-y-proyecto-unico.md) ·
[0004 — Estados, reanudación e idempotencia](0004-estados-reanudacion-e-idempotencia.md) · [Glosario](../glossary.md)
