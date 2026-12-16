---
title: Contenedores (C4 nivel 2)
owner: TBD
sources:
  - src/FonPrebel/**
  - tools/**
verified: 07804d0
status: current
---

# Contenedores (C4 nivel 2)

El repositorio produce **un solo desplegable**: la aplicación WPF `FonPrebel.exe`, proyecto `WinExe` con `TargetFramework` `net8.0-windows` (`src/FonPrebel/FonPrebel.csproj:4-12`), con una única composición de dependencias en `src/FonPrebel/App.xaml.cs:42-125`. Todo lo demás son almacenes o recursos locales de esa aplicación (base SQLite, archivos `.log`, libros `.xlsx`, PDFs, perfil de Edge) o un proceso externo que la aplicación controla (Microsoft Edge).

## Diagrama de contenedores

```mermaid
flowchart LR
    analista(["Analista"])
    subgraph app["FonPrebel.exe — aplicación WPF (.NET 8)"]
        ui["Presentación WPF<br/><i>WPF-UI 4.3.0, CommunityToolkit.Mvvm 8.3.2</i>"]
        servicios["Servicios de aplicación<br/><i>ejecución, lotes, conexiones, correo</i>"]
        pasos["25 subprocesos de fase<br/><i>PhaseSubprocess / SubprocessCatalog</i>"]
        dominio["Dominio<br/><i>entidades, enums, objetos de valor</i>"]
        excel["Lectura y escritura de Excel<br/><i>DocumentFormat.OpenXml 3.3.0</i>"]
        pdf["Generación de PDF<br/><i>PdfSharpCore 1.3.67</i>"]
        correo["Sesión y envío por Edge<br/><i>Microsoft.Playwright 1.66.0</i>"]
        persistencia["Persistencia local<br/><i>EF Core 8.0.33 + SQLite</i>"]
        bitacoras["Bitácoras<br/><i>Serilog 4.3.0 + DailyFileSink</i>"]
    end
    libros[("Archivos .xlsx locales<br/>BASE y PLANILLA")]
    pdfs[("Carpeta de salida local<br/>PDFs cifrados")]
    db[("FonPrebel.db<br/>SQLite con WAL")]
    logs[("Logs por día<br/>ejecucion.log, errores.log, inconstancias.log")]
    edge["Microsoft Edge (canal msedge)<br/>+ Outlook web"]
    analista -->|"Opera las fases y confirma cada paso"| ui
    ui -->|"Invoca casos de uso"| servicios
    servicios -->|"Marca el avance de cada subproceso"| pasos
    servicios -->|"Aplica reglas del dominio"| dominio
    servicios -->|"Lee y escribe hojas"| excel
    servicios -->|"Genera y cifra PDFs"| pdf
    servicios -->|"Prepara la lista, abre Outlook web y envía"| correo
    servicios -->|"Lee y guarda configuración, lotes y estados"| persistencia
    servicios -->|"Registra el recorrido y las incongruencias"| bitacoras
    excel -->|"Lee la BASE y escribe la PLANILLA"| libros
    pdf -->|"Guarda un PDF por jubilado"| pdfs
    persistencia -->|"Abre conexiones con WAL"| db
    bitacoras -->|"Escribe tres archivos por día"| logs
    correo -->|"Controla una ventana visible de Edge"| edge
```

## Contenedores y almacenes

| Contenedor | Tecnología | Responsabilidad | Código | Desplegado como |
|---|---|---|---|---|
| Aplicación de escritorio | .NET 8 (`net8.0-windows`), WPF + WPF-UI 4.3.0, MVVM, `Microsoft.Extensions.Hosting` | Interfaz, composición de dependencias y coordinación de las cinco fases | `src/FonPrebel/FonPrebel.csproj:4-32`; `src/FonPrebel/App.xaml.cs:42-125` | `FonPrebel.exe` autocontenido `win-x64` (ver [deployment](deployment.md)) |
| Base local | SQLite vía `Microsoft.EntityFrameworkCore.Sqlite` 8.0.33 | Configuración, lotes, ejecuciones, fases, destinatarios y huellas de insumos | `src/FonPrebel/Infrastructure/Database/AppDbContext.cs:18-30`; `src/FonPrebel/Domain/Entities/` | Archivo local `%LOCALAPPDATA%\FonPrebel\Database\FonPrebel.db` (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:80`; `src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs:16,39`) |
| Subprocesos de fase | Enumeración y catálogo en el mismo proceso (`PhaseSubprocess`, `SubprocessCatalog`) | Modela los 25 subprocesos lógicos (5/8/5/4/3) que alimentan el anillo por fase; la pantalla Ejecución expone las fases 1 a 4 en `RunPhases` | `src/FonPrebel/Application/Execution/PhaseSubprocess.cs:12-48`; `src/FonPrebel/Application/Execution/SubprocessCatalog.cs:14-45`; `src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:83-86` | No es un proceso del sistema operativo ni un desplegable aparte |
| Lectura y escritura de Excel | `DocumentFormat.OpenXml` 3.3.0 | Lee la BASE, escribe la PLANILLA y verifica lo escrito | `src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookReader.cs`; `src/FonPrebel/Infrastructure/Excel/OpenXmlWorkbookWriter.cs` | Bibliotecas dentro de `FonPrebel.exe`; opera sobre `.xlsx` locales |
| PDF | `PdfSharpCore` 1.3.67 | Genera y cifra un PDF por jubilado | `src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:12-30`; `src/FonPrebel/Infrastructure/Pdf/PdfReportBuilder.cs:254-262` | Bibliotecas dentro de `FonPrebel.exe`; escribe en la carpeta de salida |
| Correo por Edge | `Microsoft.Playwright` 1.66.0 sobre el Edge instalado | Sesión en Outlook web y envío de un correo por jubilado | `src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:28-53`; `src/FonPrebel/Application/Services/EmailSendingService.cs:9-30` | Proceso externo que la aplicación controla (`msedge`); no se descarga ni se empaqueta |
| Bitácoras | `Serilog` 4.3.0 + `DailyFileSink` | Tres archivos por día en `Logs\YYYY-MM-DD\` | `src/FonPrebel/Infrastructure/Logging/FonPrebelLogging.cs:39-79`; `src/FonPrebel/Infrastructure/Logging/DailyFileSink.cs:16-55` | Archivos bajo `%LOCALAPPDATA%\FonPrebel\Logs\` (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:83,97-108`) |
| Perfil de Edge de Outlook | Carpeta local persistente | Conserva la sesión de Outlook entre corridas y reinicios | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:88-94` | Carpetas `Edge\Outlook` bajo `%LOCALAPPDATA%\FonPrebel` |
| Herramienta de ensayo (desarrollo) | Consola `net8.0-windows` (`tools/FonPrebel.Ensayo`) | Ensaya el llenado de la PLANILLA sin escribir, o con `--escribir` | `tools/FonPrebel.Ensayo/Program.cs:5-25`; `ensayo.bat:14` | No forma parte del publicado: `tools/publicar.ps1:23,60` publica solo `src/FonPrebel/FonPrebel.csproj` |

## Lo que no es un desplegable separado

- **No hay servidor ni API HTTP**: la aplicación es un único `WinExe` WPF y no existe otro proyecto de producción (`src/FonPrebel/FonPrebel.csproj:4-12`; `FonPrebel.sln:1-16`).
- **No hay servicio de Windows ni proceso en segundo plano independiente**: la única composición es el host de la aplicación WPF (`src/FonPrebel/App.xaml.cs:42-125`).
- **No hay cola ni bus de mensajes**: los 25 «subprocesos» son pasos lógicos de la corrida en el mismo proceso (`src/FonPrebel/Application/Execution/PhaseSubprocess.cs:3-48`); no hay `Process.Start` en `src/FonPrebel`.
- **No hay base de datos central**: la sección «Inicio de sesión» está deshabilitada y reservada a una etapa posterior (`src/FonPrebel/Presentation/ViewModels/LoginViewModel.cs:4-10`).
- **No hay pipeline de CI**: el repositorio no contiene flujos de trabajo de CI; `.atl/` es una caché local del registro de skills, ignorada por su propio `.gitignore` (ver [deployment](deployment.md)).
- **No hay otro artefacto publicado**: `publish/` contiene únicamente `FonPrebel` y `FonPrebel-win-x64.zip` generados desde el único proyecto de producción (`tools/publicar.ps1:23-26,60-98`).

## Open questions

- Propietario y procedimiento para instalar y actualizar Microsoft Edge en el equipo del analista — `TBD (owner: TBD)`.
- Si la futura base central SQL Server se integrará como un contenedor adicional del contexto — `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:68-73`).
- La pantalla Ejecución expone cuatro fases en `RunPhases` y el catálogo define tres subprocesos para la fase 5 (informe): cuándo y cómo se expone la fase 5 en la corrida — `TBD (owner: TBD)` (`src/FonPrebel/Presentation/ViewModels/Execution/ExecutionViewModel.Run.cs:83-86`; `src/FonPrebel/Application/Execution/SubprocessCatalog.cs:42-44`).
