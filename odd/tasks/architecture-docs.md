# Architecture docs init (`docs/`)

Feature `architecture-docs` — skill `architecture-docs`, command `init`; branch `feature/fonprebel-app`; verified against HEAD `07804d0`.
Scope: `docs/**`, `odd/tasks/architecture-docs.md`, pointer at `database/DatabaseDictionary.md`. No application code changes.

## Specs

S1 — The user invoked the `architecture-docs` skill with command `init`. The skill's init steps are binding (verbatim):
> 1. Explore: README, package manifests, entry points, framework, config and env files, infrastructure (Dockerfile, compose, Terraform, CI workflows), database schema or migrations, API routes, existing docs and ADRs. List the containers (deployables) and the features (business capabilities, usually top-level modules).
> 2. Propose the plan to the user before writing: the documents you will create, the features you found, what you can generate, and the questions you need answered. Wait for confirmation unless the user said to proceed.
> 3. Create the structure from `references/structure.md`, filling each document from `references/templates/`. Fill only what you can ground; everything else is `TBD` plus an Open question. Track the units (an area or a feature each) in your task list and keep it current as they land: the person following along sees progress only through it. If you hand units to subagents, launch one batch per call, a few units at most, and mark the batch's tasks done (or blocked, with the reason) as soon as it returns, before launching the next. Never run the whole plan inside one long script: the list cannot change until the script ends.
> 4. Write `docs/README.md` last: what the project is, how to run it locally, and a link to every document with one line each.
> 5. Run `node scripts/docs-check.mjs` from the repository root (path relative to this skill) and fix what it reports.
> 6. Report: documents created, what is generated and how to regenerate it, the open questions grouped by owner.

S2 — User decisions on the plan questionnaire (verbatim): "Migrar el contenido al árbol nuevo" and "Sí, uno por decisión (0001–0005)".
Consequences: the content of `docs/diseno/*`, `docs/guia-instalacion.md`, `docs/00-mapa-de-la-documentacion.md` and `database/DatabaseDictionary.md` is rewritten into the new tree; the old files stay as pointer stubs with `status: stale`. ADRs `0001`–`0005` are created from the D1–D5 decisions recorded in `docs/diseno/`.

S3 — User message (verbatim): "pues si lo que haras ayudara a mantener mejor el orden, y si quitaras archivos basura, y reordenar muchisimo mejor procede sino no, dejemos asi tu me diras"
Consequence: authorization to proceed; "archivos basura" is checked and reported, nothing tracked is deleted without evidence that it is junk.

S4 — Skill rules that apply to every document (verbatim excerpts):
> **Ground every statement.** Name the file, symbol or command it comes from (`src/payments/service.ts:PaymentService.capture`). Read the code before writing about it; never describe code you have not opened.
> **Never invent numbers or policy.** SLOs, latency targets, retention, scale limits, roles and permissions, costs, compliance scope: take them from the code, config or the user. If none says, write the question under **Open questions** in that document and leave the value as `TBD (owner: …)`.
> **Mark inference.** Anything deduced rather than read (intent, why a module exists) goes in as `> Inferred: …` so a human confirms or corrects it.
> **One fact, one place.** Link instead of copying. The glossary defines terms; other docs link to it.
> **Match the project.** Write in the language the existing docs (or README) use; follow its naming and folder conventions if it already has docs. → Spanish.
> **Diagrams are Mermaid** inside fenced ` ```mermaid ` blocks, using `flowchart`, `sequenceDiagram`, `stateDiagram-v2`, `erDiagram` and `classDiagram` only. Keep one idea per diagram, under ~25 nodes. No emoji in diagrams.
> **Small, reviewable changes.** Never delete a human-written section; mark it stale instead.

S5 — Front matter on every document under `docs/` (except `docs/README.md`): `title`, `owner` (`TBD`), `sources` (repository-relative globs of the code the doc describes), `verified: 07804d0`, `status: current`. `docs-check.mjs` parses scalars and `  - item` string lists only; it flags missing keys, broken relative links, malformed Mermaid fences, and any document whose `sources` changed since `verified`.

S6 — Feature decomposition for this repository: `docs/features/lotes/`, `docs/features/planilla/`, `docs/features/correo/`. Settings/connections belong to `docs/operations/config.md` and `docs/security/auth.md`; history/logs/metrics are linked from `docs/operations/errors.md` and `docs/features/lotes/flows.md`. No `docs/api/` (desktop app, no HTTP API).

## Tasks

- T1 — Evidence map of stack, deployable, features, data model, config, security, existing docs — S1 — route: gentle-ai-explore (task `mxpdxxse-1-6463`) — commit: n/a (exploration).
- T2 — Write `docs/architecture/{c4-context,c4-containers,deployment,nfr}.md` — S1, S2, S4, S5 — route: gentle-ai-worker — commit: af27b39.
- T3 — Write `docs/security/{auth,data-classification,threat-model}.md` — S1, S2, S4, S5 — route: gentle-ai-worker — commit: cd204ef.
- T4 — Write `docs/operations/{local-setup,deploy-and-rollback,config,errors}.md` (+ `runbooks/*.md` only if grounded) — S1, S2, S4, S5 — route: gentle-ai-worker — commit: c9600ba (docs), 66c43f2 (runbooks).
- T5 — Write `docs/features/lotes/{README,data,states,flows}.md` — S1, S2, S4, S5, S6 — route: gentle-ai-worker — commit: 356772d (README y datos), ce4d4df (estados y flujos).
- T6 — Write `docs/features/planilla/{README,data,states,flows}.md` — S1, S2, S4, S5, S6 — route: gentle-ai-worker — commit: 27c17cd.
- T7 — Write `docs/features/correo/{README,data,states,flows}.md` — S1, S2, S4, S5, S6 — route: gentle-ai-worker — commit: 4994fa2.
- T8 — Write `docs/adr/0001`–`0005` and `docs/glossary.md` — S1, S2, S4, S5 — route: gentle-ai-worker — commit: 3a4aa36 (ADR), b0cf844 (glosario).
- T9 — Migrate old docs to pointer stubs with front matter: `docs/diseno/*`, `docs/guia-instalacion.md`, `docs/00-mapa-de-la-documentacion.md`, `database/DatabaseDictionary.md` — S2, S4 — route: parent — commit: b0cf844.
- T10 — Write `docs/README.md` (last) and record the junk check — S1, S3 — route: parent — commit: b0cf844 (junk check: L5/L9).
- T11 — Run `node <skill>/scripts/docs-check.mjs` from repo root and fix findings — S1, S5 — route: parent — commit: b0cf844 (findings fixed in that slice; run verified at 4994fa2, see L9).
- T12 — Commit work units on `feature/fonprebel-app` (docs only) — S1 — route: parent — commit: this commit (self).

## Log

L1 — User request (verbatim): `<skill name="architecture-docs" location="C:\Users\Alejandro Reyes\.gentle-shell\agent\git\github.com\ismaelosuna7824\gentle-architecture-docs\skills\architecture-docs\SKILL.md"> … init`.

L2 — Explorer map (`mxpdxxse-1-6463`): WPF `net8.0-windows` (WPF-UI 4.3.0, CommunityToolkit.Mvvm 8.3.2), EF Core 8 Sqlite, DocumentFormat.OpenXml, PdfSharpCore, Playwright, Serilog, DPAPI; single deployable published by `tools/publicar.ps1` (`publish/FonPrebel`, self-contained win-x64, zip); runtime data in `%LOCALAPPDATA%\Fonprebel`; no CI pipeline (`.atl` is the local skill-registry cache); 7 DbSets, 3 migrations, hand-written `database/DatabaseDictionary.md` (stale: missing `BatchExecution.PlanillaBackupPath/PlanillaPath`); `docs/diseno/02-modelo-datos.md` stale (still lists `EmailConfiguration.Host/Port`); `docs/00-mapa-de-la-documentacion.md` cites spec v0.17 vs v0.33. All docs Spanish, no front matter. No `scripts/` or `docs-check` in the repo.

L3 — User answers (verbatim): "Migrar el contenido al árbol nuevo"; "Sí, uno por decisión (0001–0005)"; free text: "no entiendo que estas haciendo que es todo esto" (features) and "no se si decirte que arranques pero para que es eso de doc, que tengo yo o que" (confirm). Parent stopped and explained what the skill is, what docs already exist and what init adds.

L4 — User (verbatim): "pues si lo que haras ayudara a mantener mejor el orden, y si quitaras archivos basura, y reordenar muchisimo mejor procede sino no, dejemos asi tu me diras".

L5 — Operational check (parent, before writes): `git rev-parse --short HEAD` = `07804d0`; worktree clean; ignored local build dirs present (`bin/`, `obj/`, `.vs/`, `publish/`); `.atl/` holds a local skill-registry cache, ignored by its own `.gitignore`; tracked root business assets (`*.xlsx`, `*.docx`, logo) and `Specs/historico/` (v0.14–v0.32) are tracked and intentional-looking. No tracked junk found; nothing deleted.

L6 — Parent decision (decomposition): 3 features (`lotes`, `planilla`, `correo`); settings/connections → `operations/config.md` + `security/auth.md`; no `docs/api/`; no generator exists (ERD/dictionary grounded in `Domain/Entities`, `Infrastructure/Database/Configurations`, `AppDbContextModelSnapshot.cs`, migrations; regeneration command `dotnet ef migrations` from `database/DatabaseDictionary.md:261`).

L7 — T8 first worker attempt (`mxph6vk7-8-66q2`) failed with a provider network error (`getaddrinfo ENOTFOUND api.nan.builders`) before writing any file (`docs/adr/`, `docs/glossary.md` absent). Relaunched as `mxphjh0k-9-40zr` with the same scope; not a task-local cause.

L8 — T9 decision (parent): `docs/diseno/01-arquitectura.md`, `02-modelo-datos.md`, `04-configuracion.md`, `docs/guia-instalacion.md`, `docs/00-mapa-de-la-documentacion.md` and `database/DatabaseDictionary.md` became stale pointer stubs with front matter (`verified: 07804d0`, `sources:` empty, `status: stale`). `docs/diseno/03-pantallas.md` was NOT migrated by any worker (no new document type covers screens); it stays as the live screen-design document with front matter `verified: TBD`, `status: draft`, sources `src/FonPrebel/Presentation/**` and `Specs/especificacion-fon-prebel.md`, and its entry link repointed to `docs/README.md`. The precedence rules of `00-mapa` are carried into `docs/README.md`.

L9 — T11/T10 evidence (parent). `node <skill>/scripts/docs-check.mjs` from repo root at HEAD `4994fa2`: `docs-check: 5 finding(s) in 5 of 39 document(s)`, exit code 0. The 5 findings are all `[stale] Marked stale.` on the 5 intentional pointer stubs (`docs/00-mapa-de-la-documentacion.md`, `docs/diseno/01-arquitectura.md`, `docs/diseno/02-modelo-datos.md`, `docs/diseno/04-configuracion.md`, `docs/guia-instalacion.md`); no broken relative links, no front-matter problems, no malformed Mermaid fences, no `sources` staleness. T10 junk check (from L5): no tracked junk found; nothing deleted.

L10 — T12 commit slices on `feature/fonprebel-app` (docs/database/odd only, no code or tests), in order: `b0cf844` docs(arbol) (índice, glosario y punteros heredados; 9 files); `3a4aa36` docs(adr) (0001–0005; 5 files); `af27b39` docs(arquitectura) (4 files); `cd204ef` docs(seguridad) (3 files); `c9600ba` docs(operaciones) setup/despliegue/configuración/errores (4 files); `66c43f2` docs(operaciones) runbooks (3 files); `356772d` docs(lotes) README y datos (2 files) + `ce4d4df` docs(lotes) estados y flujos (2 files) — lotes split because it exceeded ~800 authored lines; `27c17cd` docs(planilla) (4 files, 686 lines, single slice); `4994fa2` docs(correo) (4 files, 696 lines, single slice); and this commit docs(odd) with the task hashes and evidence.
