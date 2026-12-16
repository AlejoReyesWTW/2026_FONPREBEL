---
title: 0001 — Plataforma .NET 8 LTS, proyecto único y librerías
owner: TBD
sources:
  - global.json
  - FonPrebel.sln
  - src/FonPrebel/FonPrebel.csproj
  - src/FonPrebel/App.xaml.cs
  - src/FonPrebel/app.manifest
  - src/FonPrebel/Infrastructure/Excel/**
  - src/FonPrebel/Infrastructure/Pdf/**
  - src/FonPrebel/Infrastructure/Outlook/**
  - src/FonPrebel/Infrastructure/Logging/**
  - src/FonPrebel/Infrastructure/Security/**
  - src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs
  - .config/dotnet-tools.json
  - tools/**
verified: 07804d0
status: current
---

# 0001. Plataforma .NET 8 LTS, proyecto único y librerías

- **Status:** accepted
- **Date:** 2026-11-06 (fecha en que se cerraron D-01 a D-04, según el texto original de `docs/diseno/01-arquitectura.md` en `07804d0`)
- **Deciders:** el usuario (rol `TBD (owner: TBD)`)
- **Affects:** [lotes](../features/lotes/README.md), [planilla](../features/planilla/README.md), [correo](../features/correo/README.md) y el único contenedor de [la aplicación](../architecture/c4-containers.md)

## Context

La especificación fija el stack: C# .NET, WPF con WPF-UI de Lepoco y MVVM
(`Specs/especificacion-fon-prebel.md:85-96`), SQLite local con EF Core, LINQ y sin SQL en texto
(`Specs/especificacion-fon-prebel.md:100-106`), DPAPI para los secretos
(`Specs/especificacion-fon-prebel.md:110-112`), OpenXml SDK para Excel aislado tras contrato propio
(`Specs/especificacion-fon-prebel.md:113-120`), bitácoras en archivo y configuración en SQLite sin archivo `.env`
(`Specs/especificacion-fon-prebel.md:121-123`). La arquitectura son cuatro capas con responsabilidades separadas y
un solo `FonPrebel.csproj` en la estructura orientativa (`Specs/especificacion-fon-prebel.md:129-180`), «evitando
sobreingeniería» (`Specs/especificacion-fon-prebel.md:182-184`) y sin crear proyectos que no aporten
desacoplamiento real (`Specs/especificacion-fon-prebel.md:97-99`).

La restricción que decidió la versión de la plataforma: el equipo de trabajo tiene **Visual Studio 2022** y el
usuario usa además Visual Studio 2026, y la solución debe abrir, compilar y ejecutar en ambos. La decisión quedó
registrada en D-01 a D-03 de `docs/diseno/01-arquitectura.md` (hoy puntero: [../diseno/01-arquitectura.md](../diseno/01-arquitectura.md);
texto original en el historial de git, `07804d0`), y la especificación dejó cerrado «.NET 8 LTS» con EF Core
alineado en 8.x (`Specs/especificacion-fon-prebel.md:2200-2202`). Hoy `global.json` declara el SDK `8.0.100` con
`rollForward: latestMajor` (`global.json:1-7`), así que el SDK instalado compila `net8.0-windows` sin instalar el SDK 8.

## Decision

- **Plataforma:** .NET 8 LTS con `TargetFramework` `net8.0-windows`, `OutputType` `WinExe`, `UseWPF` y manifiesto
  de aplicación (`src/FonPrebel/FonPrebel.csproj:3-13`), más `global.json` con SDK `8.0.100` y `rollForward`
  `latestMajor` (`global.json:1-7`).
- **Estructura:** un solo proyecto de producción `src/FonPrebel/FonPrebel.csproj`, con las capas separadas por
  carpeta (`Presentation`, `Application`, `Domain`, `Infrastructure`, `Assets`); en la solución conviven además el
  proyecto de pruebas y la herramienta de ensayo (`FonPrebel.sln:6-17`).
- **Interfaz y patrón:** WPF con `WPF-UI` 4.3.0 y MVVM con `CommunityToolkit.Mvvm` 8.3.2
  (`src/FonPrebel/FonPrebel.csproj:16,31`).
- **Excel:** `DocumentFormat.OpenXml` 3.3.0, encerrado en `Infrastructure/Excel/**`
  (`src/FonPrebel/FonPrebel.csproj:17-18`; `src/FonPrebel/App.xaml.cs:98-108`).
- **PDF:** `PdfSharpCore` 1.3.67, cifrado con la cédula
  (`src/FonPrebel/FonPrebel.csproj:26`; `src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:12-31`).
- **Correo:** Microsoft Edge con Outlook web por `Microsoft.Playwright` 1.66.0, encerrado en
  `Infrastructure/Outlook/**` (`src/FonPrebel/FonPrebel.csproj:25`; `src/FonPrebel/App.xaml.cs:63-73`), porque el
  banco no habilitó SMTP ni relay (`Specs/especificacion-fon-prebel.md:1776-1781`).
- **Persistencia, secretos y bitácoras:** EF Core 8.0.33 con proveedor SQLite
  (`src/FonPrebel/FonPrebel.csproj:19-23`), DPAPI con `System.Security.Cryptography.ProtectedData` 8.0.0
  (`src/FonPrebel/FonPrebel.csproj:30`), Serilog 4.3.0 con sinks de archivo
  (`src/FonPrebel/FonPrebel.csproj:27-29`).
- **Composición:** un único punto de composición con `HostBuilder` en `src/FonPrebel/App.xaml.cs:42-125`; la raíz
  de datos local se resuelve una vez en `%LOCALAPPDATA%\FonPrebel` (`src/FonPrebel/App.xaml.cs:38-40`).

## Alternatives considered

| Option | Why not |
|---|---|
| .NET 10 | Visual Studio 2022 no lo admite y la solución tiene que compilar en VS 2022 y en VS 2026 (D-03; texto original en `docs/diseno/01-arquitectura.md` en `07804d0`). La especificación cerró .NET 8 LTS (`Specs/especificacion-fon-prebel.md:2200-2202`) |
| Un proyecto por capa (Presentation, Application, Domain, Infrastructure separados) | La estructura orientativa del spec muestra un único `FonPrebel.csproj` con las capas por carpeta (`Specs/especificacion-fon-prebel.md:145-180`) y prohíbe crear proyectos que no aporten desacoplamiento real (`Specs/especificacion-fon-prebel.md:97-99`) |
| ClosedXML para Excel | Descartada por la prueba de fidelidad del Anexo H.2: al guardar perdía 227 de 410 reglas de formato condicional, los resultados en caché de las 5.480 fórmulas y recortaba la precisión a quince dígitos (`Specs/especificacion-fon-prebel.md:113-120`) |
| iText o PDFsharp 6 para el PDF | AGPL o licencia comercial en un banco; la única librería libre que cifra con contraseña es PdfSharpCore, MIT (`src/FonPrebel/App.xaml.cs:110-111`) |
| QuestPDF para el PDF | No cifra, y el PDF debe protegerse con la cédula (`src/FonPrebel/App.xaml.cs:110-111`; `Specs/especificacion-fon-prebel.md:747-748`) |
| Servidor SMTP (MailKit) para el correo | El banco no habilitó SMTP ni relay: el envío usa Edge con Outlook web y reemplaza al servidor SMTP (`Specs/especificacion-fon-prebel.md:1776-1781`; `src/FonPrebel/Domain/Entities/EmailConfiguration.cs:16-21`) |
| Servicio de Windows y varios procesos | La aplicación es un único `WinExe` de escritorio operado por un analista: el servicio de Windows del proyecto precedente no se copió (D1, texto original en `docs/diseno/01-arquitectura.md` en `07804d0`), y hoy no hay servicio ni proceso en segundo plano independiente (ver [contenedores](../architecture/c4-containers.md)) |

La elección de `Serilog`, `CommunityToolkit.Mvvm`, `WPF-UI` y `Microsoft.Extensions.Hosting` no tiene una
alternativa registrada en la decisión: `TBD (owner: TBD)`.

> Inferred: se usan porque el spec nombra explícitamente WPF-UI y MVVM
> (`Specs/especificacion-fon-prebel.md:86-96`) y exige bitácoras en archivo (`Specs/especificacion-fon-prebel.md:121`).

## Consequences

- **Good:** un solo proyecto produce un solo ejecutable autocontenido `win-x64`
  (`tools/publicar.ps1:23-26,60-98`), sin instalar SDK ni Visual Studio en el equipo destino; la misma solución se
  compila con el SDK 8 o superior gracias a `global.json:1-7`.
- **Good:** las librerías de infraestructura quedan detrás de contratos de `Application/Interfaces`, así que el
  resto del código no depende de OpenXml, PdfSharpCore ni Playwright
  (`Specs/especificacion-fon-prebel.md:113-120`; `Specs/especificacion-fon-prebel.md:193-199`).
- **Bad:** las capas se sostienen por convención de carpetas y revisión, no por compilación separada.
  `TBD (owner: TBD)` para la fuente de esa consecuencia, que no está escrita en el spec ni en el código.

> Inferred: al vivir en un único proyecto, nada impide que una capa llame a otra que no le corresponde.
- **Bad:** .NET 8 LTS termina su soporte en noviembre de 2026 y la política de actualización de plataforma está
  pendiente con TI (`Specs/especificacion-fon-prebel.md:2200-2202`).
- **Bad:** el PDF queda cifrado con el manejador estándar de 128 bits porque PdfSharpCore no expone AES de 256
  (`src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:23-25`).
- **Follow-ups:** definir con TI la política de actualización de plataforma y, si el banco exige AES-256, revisar
  la librería de PDF (`src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:23-25`).

## Open questions

- Política de actualización de plataforma y versiones de .NET que TI autoriza — `TBD (owner: TBD)`
  (`Specs/especificacion-fon-prebel.md:2202`).
- Si el banco exige AES-256 en el cifrado del PDF — `TBD (owner: TBD)`
  (`src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:23-25`).
- Modalidad de despliegue autorizada por TI (MSI, MSIX, portable u otra) — `TBD (owner: TBD)`
  (`Specs/especificacion-fon-prebel.md:2210-2211`).

## Ver también

[Contenedores](../architecture/c4-containers.md) · [Despliegue](../architecture/deployment.md) ·
[Ejecución local](../operations/local-setup.md) · [Configuración](../operations/config.md) ·
[Requisitos no funcionales](../architecture/nfr.md) · [Glosario](../glossary.md)
