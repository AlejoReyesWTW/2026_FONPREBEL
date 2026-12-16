# FONPREBEL 2026 — documentación

Aplicación de escritorio WPF (.NET 8) para el reporte mensual de nómina de jubilados de FONPREBEL: lee la
BASE consolidada y la PLANILLA en Excel, completa la PLANILLA, genera los PDF por jubilado y envía los correos
por Outlook web. Corre local en Windows, con SQLite en `%LOCALAPPDATA%\Fonprebel`; no hay servidor ni API.

Los requisitos viven en [`Specs/especificacion-fon-prebel.md`](../Specs/especificacion-fon-prebel.md) (v0.33);
este árbol describe cómo está hecho.

## Empezá por acá

- [Cómo correrlo en local](operations/local-setup.md) · [Cómo se publica y qué reversión hay](operations/deploy-and-rollback.md)
- [Glosario](glossary.md)
- [Contexto del sistema (C4 nivel 1)](architecture/c4-context.md) → [Contenedores (C4 nivel 2)](architecture/c4-containers.md) → [Despliegue](architecture/deployment.md) · [NFR](architecture/nfr.md)

## Features (capacidades)

| Feature | Qué hace |
|---|---|
| [lotes](features/lotes/README.md) | Ciclo del lote y sus fases: crear, ejecutar por subprocesos, reanudar, cancelar y descartar |
| [planilla](features/planilla/README.md) | Lee los Excel, calcula y completa la PLANILLA, respalda y restaura, y genera los PDF por jubilado |
| [correo](features/correo/README.md) | Tarjeta de correo con contraseña cifrada (DPAPI), sesión de Outlook en Edge, envío y monitoreo de conexión |

## Decisiones (ADR)

| ADR | Estado | Decisión |
|---|---|---|
| [0001](adr/0001-plataforma-net8-y-proyecto-unico.md) | aceptada | .NET 8 LTS, un solo proyecto WPF, librerías elegidas |
| [0002](adr/0002-modelo-de-datos-sqlite-ef-core.md) | aceptada | SQLite local con EF Core 8, esquema declarado en código |
| [0003](adr/0003-pantallas-wpf-ui-fluent.md) | aceptada | Pantallas WPF con WPF-UI Fluent y siete secciones en el orden del spec |
| [0004](adr/0004-estados-reanudacion-e-idempotencia.md) | aceptada | Estados persistidos, reanudación con huellas e idempotencia por artefacto |
| [0005](adr/0005-configuracion-y-credenciales.md) | aceptada | Configuración sin valores inventados; secreto único cifrado con DPAPI |

## Operación y seguridad

- Operación: [configuración y claves](operations/config.md) · [catálogo de errores y bitácoras](operations/errors.md) · runbooks para [correo que no conecta](operations/runbooks/correo-no-conecta.md), [lote interrumpido](operations/runbooks/lote-interrumpido.md) y [base local no disponible](operations/runbooks/base-datos-no-disponible.md)
- Seguridad: [autenticación y roles](security/auth.md) · [clasificación de datos](security/data-classification.md) · [modelo de amenazas](security/threat-model.md)

## Documentos heredados

- [docs/diseno/03-pantallas.md](diseno/03-pantallas.md) — diseño de pantallas (D3). Queda acá porque el árbol de arquitectura no tiene un tipo para pantallas; está `draft` (`verified: TBD`): falta revisarlo contra el código actual.
- Son punteros `stale`, ya migrados al árbol nuevo: `docs/diseno/01-arquitectura.md`, `02-modelo-datos.md`, `04-configuracion.md`, `docs/guia-instalacion.md`, [`docs/00-mapa-de-la-documentacion.md`](00-mapa-de-la-documentacion.md) y [`database/DatabaseDictionary.md`](../database/DatabaseDictionary.md).

## Qué manda cada documento

| Documento | Qué manda | Regla |
|---|---|---|
| [`Specs/especificacion-fon-prebel.md`](../Specs/especificacion-fon-prebel.md) | **qué debe hacer** el sistema | Única fuente de requisitos; ningún otro documento puede contradecirla. Las versiones anteriores están en `Specs/historico/` con su número. |
| `docs/` (este árbol y ADRs) | **cómo está hecho y decidido** | Derivado de la spec y del código; si contradice a la spec, se corrige el documento. |
| El código (`src/`, `tests/`, `tools/`) | **qué existe** | Ante duda entre documento y código, el código es la verdad de lo que hay; el documento se corrige salvo que el código sea el defecto, que entonces se arregla en el código. |
| [`odd/tasks/fonprebel-app.md`](../odd/tasks/fonprebel-app.md) | **en qué estado está el trabajo** | Estado, no requisitos; no se copia acá. |

Cómo se resuelve un conflicto: (1) documento contra spec → gana la spec y se corrige el documento; (2) documento
contra código → el código describe lo que existe, se corrige el documento o el código según cuál esté mal;
(3) un pendiente ya resuelto se reemplaza por la decisión vigente y se deja la nota de qué lo cerró;
(4) un pendiente del negocio sin decisión queda como `TBD (owner: …)` con la pregunta concreta — no se inventa.

Orden de lectura: spec vigente → [contexto](architecture/c4-context.md) → [contenedores](architecture/c4-containers.md) → la feature que corresponda ([lotes](features/lotes/README.md), [planilla](features/planilla/README.md), [correo](features/correo/README.md)) → [operación](operations/local-setup.md) → [glosario](glossary.md).

## Mantener esto al día

Cada documento de `docs/` (salvo este índice) lleva front matter con `sources` (los archivos/globs de código que
describe) y `verified` (el commit en que se lo revisó por última vez). El documento que marca `status: stale` es
un puntero heredado. `docs/diseno/03-pantallas.md` está `draft` hasta revisarlo.

Verificar desde la raíz del repositorio (el script vive en el skill `architecture-docs`):

```bash
node <ruta-del-skill>/scripts/docs-check.mjs            # estado de todo el árbol
node <ruta-del-skill>/scripts/docs-check.mjs --json     # hallazgos en JSON
```

El chequeo reporta front matter faltante, enlaces relativos rotos, diagramas Mermaid inválidos y documentos cuyos
`sources` cambiaron desde `verified`. Si un documento quedó desactualizado, se lo corrige contra el código y se
actualiza `verified` al commit actual. Para lo que no dice ninguna fuente, se deja `TBD (owner: …)` y la pregunta
bajo **Open questions** del documento — nunca un número o política inventados.
