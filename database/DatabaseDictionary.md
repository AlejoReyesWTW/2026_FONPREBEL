---
title: Diccionario de base de datos (migrado)
owner: TBD
sources:
verified: 07804d0
status: stale
---

> **Migrado.** El diccionario por tabla vive en las features: [features/lotes/data.md](../docs/features/lotes/data.md) (`Batch`, `BatchExecution`, `PhaseExecution`, `BatchRecipient`, `ExecutionInputFingerprint`), [features/correo/data.md](../docs/features/correo/data.md) (`EmailConfiguration`) y [operations/config.md](../docs/operations/config.md) (`AppConfiguration`, claves y validaciones).
>
> El esquema real se lee de las entidades, las configuraciones Fluent y las migraciones en `src/FonPrebel/Infrastructure/Database/`. Para agregar una migración: `dotnet ef migrations add <Nombre>` (la herramienta está en `.config/dotnet-tools.json`). El texto original está en el historial de git; este archivo ya no se mantiene a mano.
