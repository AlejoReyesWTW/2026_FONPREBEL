---
title: 0002 — Modelo de datos: SQLite local con EF Core 8 y esquema declarado en código
owner: TBD
sources:
  - src/FonPrebel/Infrastructure/Database/**
  - src/FonPrebel/Domain/Entities/**
  - src/FonPrebel/Domain/Enums/**
  - src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs
verified: 07804d0
status: current
---

# 0002. Modelo de datos: SQLite local con EF Core 8 y esquema declarado en código

- **Status:** accepted
- **Date:** `TBD (owner: TBD)`
- **Deciders:** `TBD (owner: TBD)`
- **Affects:** [lotes](../features/lotes/README.md), [planilla](../features/planilla/README.md), [correo](../features/correo/README.md)

## Context

La especificación pide que el esquema «se diseñe y documente antes de implementar» partiendo de una lista de
tablas **preliminar** (`Specs/especificacion-fon-prebel.md:385-389`), con EF Core y LINQ y sin SQL en texto dentro
del código (`Specs/especificacion-fon-prebel.md:100-106`), sobre SQLite local (`Specs/especificacion-fon-prebel.md:36-38`).
Los registros que el proceso necesita están enumerados en §2.8: lote, ejecución, fase y destinatario
(`Specs/especificacion-fon-prebel.md:391-409`), más la configuración y el correo (§2.9) y la huella de los insumos
que exige el Anexo F.4 (`Specs/especificacion-fon-prebel.md:3050-3066`).

Dos fuerzas más condicionan el diseño: cada trabajador accede a SQLite con su **propio contexto de vida corta** y
nunca se comparte un contexto entre hilos (`Specs/especificacion-fon-prebel.md:873-874`), y la base vive en una
ruta local fija, nunca junto al ejecutable (`Specs/especificacion-fon-prebel.md:33-38`).

La decisión quedó registrada como **D2** en `docs/diseno/02-modelo-datos.md` (hoy puntero:
[../diseno/02-modelo-datos.md](../diseno/02-modelo-datos.md); texto original en el historial de git, `07804d0`).

## Decision

- **Motor y acceso:** SQLite con EF Core 8 y `Microsoft.EntityFrameworkCore.Sqlite`; el esquema se declara en
  entidades C# más Fluent API por entidad en `Infrastructure/Database/Configurations`, sin SQL en texto
  (`src/FonPrebel/Infrastructure/Database/AppDbContext.cs:37-42`; `src/FonPrebel/Infrastructure/Database/Configurations/**`).
- **Contexto:** `IDbContextFactory<AppDbContext>`; una instancia por operación, nunca compartida entre hilos
  (`src/FonPrebel/Infrastructure/Database/AppDbContext.cs:7-11`).
- **Tablas:** `Batch`, `BatchExecution`, `PhaseExecution`, `BatchRecipient`, `EmailConfiguration`,
  `AppConfiguration` y `ExecutionInputFingerprint` (`src/FonPrebel/Infrastructure/Database/AppDbContext.cs:18-30`).
- **Convenciones de almacenamiento:** toda fecha en UTC con ISO-8601 en `TEXT`, por un convertidor común único
  (`src/FonPrebel/Infrastructure/Database/Configurations/ModelConventions.cs:11-20`); las enumeraciones se guardan
  como `TEXT` con el nombre del valor (`src/FonPrebel/Infrastructure/Database/Configurations/EnumTextConversion.cs:5-15`);
  claves técnicas `INTEGER` y las de negocio `UNIQUE`, declaradas en cada configuración.
- **Migraciones:** versionadas y aplicadas al iniciar (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:60`);
  hoy hay tres (`InitialCreate`, `AddPlanillaRestorePoint`, `EmailCardAndDeletedRow`) y su instantánea
  (`src/FonPrebel/Infrastructure/Database/Migrations/AppDbContextModelSnapshot.cs`).
- **Concurrencia:** modo WAL y tiempo de espera ante bloqueo parametrizados en `AppConfiguration` y aplicados por
  un interceptor de conexión (`src/FonPrebel/Infrastructure/Database/SqlitePragmaInterceptor.cs:8-17,44-60`). Los
  dos `PRAGMA` de ese interceptor son la **única** excepción documentada a «sin SQL en texto»
  (`src/FonPrebel/Infrastructure/Database/SqlitePragmaInterceptor.cs:12-17`).
- **Configuración clave/valor:** `AppConfiguration` guarda una fila por parámetro registrado en
  `AppConfigurationKeys` (`src/FonPrebel/Domain/Entities/AppConfiguration.cs:13-23`;
  `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:3-7`).
- **Correo:** `EmailConfiguration` guarda una fila por cada correo puesto, con una sola activa garantizada por el
  índice único filtrado `IX_EmailConfiguration_IsActive`
  (`src/FonPrebel/Infrastructure/Database/Configurations/EmailConfigurationEntityConfiguration.cs:8-17,46-49`).
- **Huellas:** `ExecutionInputFingerprint` se agregó como tabla propia, aunque no estaba en la lista preliminar
  del spec, porque el Anexo F exige recalcular y comparar la huella de los insumos al reanudar
  (`src/FonPrebel/Domain/Entities/ExecutionInputFingerprint.cs:3-6`; `Specs/especificacion-fon-prebel.md:385-389`).

El diccionario de datos y el diagrama de entidades están en [lotes — datos](../features/lotes/data.md),
[planilla — datos](../features/planilla/data.md), [correo — datos](../features/correo/data.md) y
[Configuración](../operations/config.md); este ADR sólo registra la decisión.

## Alternatives considered

| Option | Why not |
|---|---|
| Una columna por parámetro en lugar de `AppConfiguration` clave/valor | La lista de parámetros está pendiente de confirmación y ningún parámetro tiene un valor por defecto inventado; con clave/valor se agregan parámetros sin migración y sin inventar columnas (D2; `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:3-7,84-93`; `Specs/especificacion-fon-prebel.md:520-522`) |
| Una columna `RequiresAuth` en `EmailConfiguration` | Si el banco usa autenticación integrada no hay cuenta ni secreto, y agregar la columna obligaría a un valor inventado (D2). `> Inferred:` hoy la autenticación es por Outlook web con cuenta y contraseña, así que la columna tampoco aporta (`src/FonPrebel/Domain/Entities/EmailConfiguration.cs:16-21`) |
| Excepción al «sin SQL en texto» con un `SqliteConnection` e interceptor nativo | No existe en `Microsoft.Data.Sqlite`: la librería no expone API para `journal_mode` ni `busy_timeout` (`src/FonPrebel/Infrastructure/Database/SqlitePragmaInterceptor.cs:12-17`) |
| Guardar las enumeraciones como número y las fechas como tipo nativo de la base | `> Inferred:` el convertidor de enumeraciones documenta que se guardan como texto «para que la base sea legible al revisarla»; la alternativa numérica es la que se descartó implícitamente (`src/FonPrebel/Infrastructure/Database/Configurations/EnumTextConversion.cs:5-8`) |

El resto de las convenciones (claves técnicas `INTEGER`, índices, nombres de tabla en singular) no tiene una
alternativa registrada: `TBD (owner: TBD)`.

## Consequences

- **Good:** el esquema se lee en el código de las entidades y las configuraciones, y una versión nueva de la
  aplicación funciona sobre una base existente porque las migraciones se aplican al arrancar
  (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:60`).
- **Good:** la regla de un solo correo activo la hace cumplir la base con el índice filtrado, no sólo el código
  (`src/FonPrebel/Infrastructure/Database/Configurations/EmailConfigurationEntityConfiguration.cs:12-17`).
- **Bad:** el acceso a datos arrastra dos `PRAGMA` escritas como texto, que son una excepción a la regla del §2.7
  y dependen de que `Microsoft.Data.Sqlite` no las ofrezca (`src/FonPrebel/Infrastructure/Database/SqlitePragmaInterceptor.cs:12-17`).
- **Bad:** los valores del modo WAL y del tiempo de espera no están confirmados, así que el tiempo de espera ante
  bloqueo se queda en el valor por omisión de SQLite hasta que TI lo entregue (ver [Configuración](../operations/config.md)).
- **Follow-ups:** confirmar los valores de `Database.BusyTimeoutMs` y `Database.WalEnabled`
  (`Specs/especificacion-fon-prebel.md:2203-2204`); definir la política de respaldo y recuperación de la base
  (`Specs/especificacion-fon-prebel.md:2195`).

## Open questions

- Valores del tiempo de espera ante bloqueo y de la configuración de WAL que TI autoriza — `TBD (owner: TBD)`
  (`Specs/especificacion-fon-prebel.md:2203-2204`).
- Política de respaldo y recuperación de SQLite — `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:2195`).
- Validación con TI de la ubicación local y los permisos del archivo — `TBD (owner: TBD)`
  (`Specs/especificacion-fon-prebel.md:2196`).
- `AppConfiguration.UpdatedBy` existe en la entidad pero ningún camino lo escribe — `TBD (owner: TBD)`
  (`src/FonPrebel/Domain/Entities/AppConfiguration.cs:22-23`, ver [Configuración](../operations/config.md)).

## Ver también

[lotes — datos](../features/lotes/data.md) · [planilla — datos](../features/planilla/data.md) ·
[correo — datos](../features/correo/data.md) · [Configuración](../operations/config.md) ·
[Clasificación de datos](../security/data-classification.md) · [Contenedores](../architecture/c4-containers.md) ·
[0001 — Plataforma y proyecto único](0001-plataforma-net8-y-proyecto-unico.md) ·
[0004 — Estados, reanudación e idempotencia](0004-estados-reanudacion-e-idempotencia.md) · [Glosario](../glossary.md)
