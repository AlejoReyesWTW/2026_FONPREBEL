---
title: Ejecución local
owner: TBD
sources:
  - global.json
  - .config/dotnet-tools.json
  - run.bat
  - ensayo.bat
  - tools/run-app.ps1
  - tools/FonPrebel.Ensayo/**
  - src/FonPrebel/FonPrebel.csproj
  - src/FonPrebel/App.xaml.cs
  - src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs
  - src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs
  - src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs
  - src/FonPrebel/Infrastructure/Database/AppConfigurationStore.cs
  - src/FonPrebel/Infrastructure/Logging/FonPrebelLogging.cs
  - src/FonPrebel/Infrastructure/Logging/DailyFileSink.cs
  - tests/FonPrebel.Tests/**
verified: 07804d0
status: current
---

# Ejecución local

Puesta en marcha de la aplicación en la máquina de desarrollo, desde el repositorio hasta la ventana abierta. El mapa de entornos, el diagrama de despliegue y la tabla completa de datos en tiempo de ejecución están en [Despliegue](../architecture/deployment.md).

## Requisitos

- **Windows** con el **SDK de .NET** (la aplicación es WPF `net8.0-windows`; `src/FonPrebel/FonPrebel.csproj:4-8`).
- `global.json` declara el SDK `8.0.100` con `rollForward: latestMajor` y `allowPrerelease: false` (`global.json:1-6`): el proyecto se compila con el SDK 8 o con uno mayor instalado, sin prerelease.
- El comando `dotnet` tiene que estar en el `PATH`: `run.bat` falla con un mensaje explícito si no lo encuentra (`run.bat:18-29`). En una máquina sin SDK se usa el publicado autocontenido, que no lo necesita (`run.bat:8-10,24-25`; ver [Despliegue y reversión](deploy-and-rollback.md)).
- **Herramienta local `dotnet-ef` 8.0.33**: el manifiesto `.config/dotnet-tools.json` declara `dotnet-ef` `8.0.33` con `rollForward: false` (`.config/dotnet-tools.json:1-12`). Las migraciones se aplican solas al arrancar la aplicación (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:53-66`); la herramienta se usa para generar migraciones nuevas.

> Inferred: para instalar la herramienta declarada en el manifiesto se ejecuta `dotnet tool restore` desde la raíz; el repositorio no documenta otro comando para hacerlo.

No hace falta Visual Studio: `run.bat` compila la solución con `dotnet build` (`tools/run-app.ps1:29-35`).

## Pasos

1. Abrir una consola en la raíz del repositorio. `run.bat` se ubica en su propia carpeta (`run.bat:16`).

2. (Sólo si se van a generar migraciones) instalar la herramienta local:

   ```powershell
   dotnet tool restore
   ```

3. Compilar y abrir la aplicación en un solo paso:

   ```bat
   run.bat
   ```

   o, si se prefiere PowerShell:

   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/run-app.ps1
   ```

   `run.bat` valida que exista `dotnet` y llama a `tools\run-app.ps1` con los mismos argumentos (`run.bat:18-31`). El script:

   - cierra cualquier proceso `FonPrebel` en ejecución, porque una instancia viva bloquea `FonPrebel.dll` (`tools/run-app.ps1:3-6,22-27`);
   - compila `FonPrebel.sln` en Debug con `dotnet build FonPrebel.sln -v q`, salvo que se pase `-SkipBuild` (`tools/run-app.ps1:12-14,29-35`);
   - comprueba que exista `src/FonPrebel/bin/Debug/net8.0-windows/FonPrebel.exe` y lo inicia (`tools/run-app.ps1:20,37-42`).

   `run.bat -SkipBuild` omite la compilación y abre el ejecutable ya compilado (`run.bat:12-14`).

4. Para ejecutar las pruebas (xUnit; `tests/FonPrebel.Tests/FonPrebel.Tests.csproj:4,12-14`), desde la raíz:

   ```powershell
   dotnet test
   ```

   o, de forma explícita sobre la solución: `dotnet test FonPrebel.sln --nologo`. La solución incluye el proyecto de producción, el de pruebas y la herramienta de ensayo (`FonPrebel.sln:8,12,16`).

5. Herramienta de ensayo del llenado (sin interfaz, no forma parte del publicado): `ensayo.bat` exige cuatro argumentos —ruta y hoja del Consolidado 1, ruta y hoja del Consolidado 2— y ejecuta `dotnet run --project tools\FonPrebel.Ensayo --configuration Release -- ...` (`ensayo.bat:1-14`). Sin argumentos suficientes imprime el uso y termina con código 2 (`ensayo.bat:3-12`).

   ```bat
   ensayo.bat "C:\ruta\BASE DE ASEGURADOS CONSOLIDADA TODAS LAS POLIZAS_2026.xlsx" AGOSTO "C:\ruta\FINAL PLANILLA.xlsx" "AGOSTO 2026"
   ```

   Sin `--escribir` sólo informa qué escribiría y no modifica archivos; con `--escribir` escribe en el Consolidado 2 tras pedir confirmación, y `--si` omite la pregunta (`tools/FonPrebel.Ensayo/Program.cs:5-29,84-112`). El escritor crea antes un respaldo verificado en la carpeta `Respaldo`, junto al original (`tools/FonPrebel.Ensayo/Program.cs:12-16,103`). Rechaza escribir si el Consolidado 1 y el 2 son el mismo archivo (`tools/FonPrebel.Ensayo/Program.cs:39-43`), si hay asuntos que bloquean el cálculo (`:63-72`) o si hay conflictos (`:90-95`).

## Verificar

- La ventana principal se abre y en la bitácora del día aparece `Aplicación iniciada — versión …` (`src/FonPrebel/App.xaml.cs:133`); si la base se preparó, `Base de datos local preparada` (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:60-65`).
- La base local existe en `%LOCALAPPDATA%\FonPrebel\Database\FonPrebel.db` (nombre de carpeta definido en `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:15,57-62`; archivo en `src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs:16,39`).
- `dotnet test FonPrebel.sln --nologo` termina sin pruebas con error.

## Qué aparece en el primer arranque

La raíz de datos locales se resuelve una sola vez al construir `App`, con `%LOCALAPPDATA%` + la carpeta `FonPrebel` (`src/FonPrebel/App.xaml.cs:40`; `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:15,57-62`). El constructor crea la raíz y cada subcarpeta se crea al consultarse (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:65-74,118-122`).

| Ruta bajo `%LOCALAPPDATA%\FonPrebel` | Cuándo se crea / qué contiene | Fuente |
|---|---|---|
| `Database\FonPrebel.db` | Al iniciar, `Database.Migrate()` crea el archivo si no existe y aplica las migraciones pendientes; la aplicación nunca lo borra ni lo recrea | `src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs:16,33-42`; `src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:53-78` |
| `Logs\YYYY-MM-DD\ejecucion.log` | Carpeta del día creada al resolver la ruta; el archivo se crea con la primera línea (el arranque escribe la primera) | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:36,54,97-101`; `src/FonPrebel/Infrastructure/Logging/DailyFileSink.cs:36-46,96-111`; `src/FonPrebel/App.xaml.cs:133` |
| `Logs\YYYY-MM-DD\errores.log` | Sólo recibe `Error` y superiores; no se crea hasta que hay una línea de error | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:39,104`; `src/FonPrebel/Infrastructure/Logging/FonPrebelLogging.cs:46,77` |
| `Logs\YYYY-MM-DD\inconsistencias.log` | Sólo recibe incongruencias de datos marcadas | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:42,107-108`; `src/FonPrebel/Infrastructure/Logging/FonPrebelLogging.cs:47,65,78`; `src/FonPrebel/Infrastructure/Logging/InconsistencyLog.cs:31,35-40` |
| `Logs\YYYY-MM-DD\execution.log`, `errors.log` | Nombres anteriores: los días ya escritos se conservan así, sin renombrar; la pantalla los resuelve por día | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:44-51,110-116`; `src/FonPrebel/Infrastructure/FileStorage/LogFileCatalog.cs:31-44,61-69` |
| `Salida\` | Carpeta local de salida por defecto cuando no hay carpeta de salida configurada | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:24,86`; `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:30-35` |
| `Edge\Outlook\` | Perfil persistente de Edge para Outlook web; se consulta al abrir la sesión y no se borra al cerrar la aplicación | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:30-33,88-94`; `src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:11,25` |

Al terminar el arranque, la aplicación registra las claves de `AppConfiguration` (siembra idempotente) y carga la configuración antes de mostrar la ventana (`src/FonPrebel/App.xaml.cs:148-163`; `src/FonPrebel/Infrastructure/Database/AppConfigurationStore.cs:171-224`). Los valores que el analista debe cargar en Configuración están en [Configuración](config.md).

> Inferred: no se encontró limpieza ni retención automática de las bitácoras ni de `Salida\`; el único vaciado es el botón de la pantalla Logs (`src/FonPrebel/Infrastructure/Logging/DailyFileSink.cs:65-94`; `src/FonPrebel/Presentation/ViewModels/LogsViewModel.cs:175-212`).

## Problemas frecuentes

| Síntoma | Causa / qué hacer | Fuente |
|---|---|---|
| `No se encontro el SDK de .NET (el comando "dotnet").` | `dotnet` no está en el `PATH`. Instalar el SDK o usar el publicado autocontenido. | `run.bat:18-29`; `publicar.bat:10-20` |
| La compilación falla con `The process cannot access the file because it is being used by another process` | Una instancia viva bloquea `FonPrebel.dll`. `run.bat` la cierra antes de compilar; si se compila desde el IDE, cerrar la ventana de la aplicación. | `tools/run-app.ps1:3-6,22-27` |
| `No existe el ejecutable: … Compilá primero sin -SkipBuild.` | Se usó `-SkipBuild` sin haber compilado antes. Ejecutar `run.bat` sin `-SkipBuild`. | `tools/run-app.ps1:12-14,37-39` |
| Diálogo `Base de datos no disponible` y la aplicación se cierra | No se pudieron preparar las migraciones. La base existente no se borra ni se recrea; el mensaje pide revisar `errores.log` del día antes de reabrir. Ver [La base de datos local no está disponible](runbooks/base-datos-no-disponible.md). | `src/FonPrebel/App.xaml.cs:140-146,194-206`; `src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:67-78` |
| `No se pudo acceder a la configuración porque la base de datos local no está disponible.` | La base local no se pudo leer o escribir. No se modificó nada; revisar `errores.log` y [Errores](errors.md). | `src/FonPrebel/Presentation/ViewModels/SettingsViewModel.cs:27-29,257-260,347-355`; `src/FonPrebel/Infrastructure/Database/AppConfigurationStore.cs:273-279` |
| `No se pudo leer la bitácora del día: …` o `No se pudo vaciar la bitácora del día: …` | La pantalla Logs no pudo leer o truncar el archivo (permisos, archivo tomado). El mensaje muestra el motivo; volver a intentar con el botón de refrescar o de vaciar. | `src/FonPrebel/Presentation/ViewModels/LogsViewModel.cs:135,212` |
| `ERROR DE LECTURA: …` o `ERROR DE ESCRITURA: …` en `ensayo.bat` | El libro no existe, no se puede abrir, no es un `.xlsx` válido, la hoja no existe o el escritor rechazó la escritura (por ejemplo, el respaldo no se pudo crear). El original queda intacto. | `tools/FonPrebel.Ensayo/Program.cs:126-134`; `src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs:51-112` |

## Open questions

- Versión mínima de Windows y requisitos de entorno del equipo de desarrollo — `TBD (owner: TBD)`; el código sólo declara WPF `net8.0-windows` (`src/FonPrebel/FonPrebel.csproj:4-8`).
- Comando oficial documentado para restaurar `dotnet-ef`; el repositorio sólo declara el manifiesto (`.config/dotnet-tools.json:1-12`) — `TBD (owner: TBD)`.
- Retención y limpieza de las bitácoras y de `Salida\` en la máquina de desarrollo — `TBD (owner: TBD)`; no hay purga automática en el código (`src/FonPrebel/Infrastructure/Logging/DailyFileSink.cs:65-94`).
- Valores reales de las rutas de la BASE y la PLANILLA y demás parámetros de Configuración — `TBD (owner: TBD)` (ver [Configuración](config.md)).
