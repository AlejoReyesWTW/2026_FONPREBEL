---
title: Despliegue
owner: TBD
sources:
  - run.bat
  - publicar.bat
  - ensayo.bat
  - global.json
  - .config/dotnet-tools.json
  - tools/**
  - src/FonPrebel/FonPrebel.csproj
  - src/FonPrebel/app.manifest
  - src/FonPrebel/App.xaml.cs
  - src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs
  - src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs
verified: 07804d0
status: current
---

# Despliegue

La aplicación es un único ejecutable de escritorio que corre en el equipo Windows del analista (`Specs/especificacion-fon-prebel.md:33-36`; `src/FonPrebel/FonPrebel.csproj:4-12`). El desarrollo se ejecuta con el SDK de .NET 8 y la entrega se genera como publicado autocontenido `win-x64` que no necesita SDK ni Visual Studio en la máquina destino (`tools/publicar.ps1:4-9,60`; `run.bat:8-10`). No hay servidores, entornos remotos ni pipeline de CI: el despliegue es manual con los scripts del repositorio.

## Diagrama de despliegue

```mermaid
flowchart TB
    subgraph dev["Máquina de desarrollo (requiere SDK de .NET 8)"]
        repo["Repositorio<br/>FonPrebel.sln"]
        ejecutar["run.bat → tools/run-app.ps1<br/>cierra instancia viva, compila y abre"]
        publicar["publicar.bat → tools/publicar.ps1<br/>dotnet publish autocontenido win-x64"]
    end
    subgraph destino["Equipo del analista (sin SDK ni Visual Studio, sin administrador)"]
        app["FonPrebel.exe<br/>carpeta local descomprimida"]
        datos[("Datos locales<br/>%LOCALAPPDATA%\FonPrebel")]
    end
    repo -->|"compila en Debug"| ejecutar
    repo -->|"compila en Release y empaqueta"| publicar
    publicar -->|"deja publish/FonPrebel y publish/FonPrebel-win-x64.zip"| paquete["Paquete .zip<br/>copia manual por el medio que autorice TI"]
    paquete -->|"se descomprime y se ejecuta"| app
    app -->|"crea base, bitácoras, perfil de Edge y salida"| datos
```

## Dónde corre

| Entorno | Dónde corre | Cómo se despliega | Datos |
|---|---|---|---|
| Desarrollo | Máquina con SDK de .NET 8 (o Visual Studio 2022/2026); ejecuta `src\FonPrebel\bin\Debug\net8.0-windows\FonPrebel.exe` (`tools/run-app.ps1:20`) | `run.bat` valida la presencia de `dotnet` y llama a `tools/run-app.ps1` (`run.bat:18-31`); el script cierra una instancia viva, ejecuta `dotnet build FonPrebel.sln -v q` y abre el ejecutable (`tools/run-app.ps1:22-41`) | `%LOCALAPPDATA%\FonPrebel` del usuario de desarrollo (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:57-62`) |
| Publicación | Máquina de desarrollo con SDK de .NET 8 | `publicar.bat` valida `dotnet` y llama a `tools/publicar.ps1` (`publicar.bat:10-22`); el script deja `publish\FonPrebel\` y `publish\FonPrebel-win-x64.zip` (`tools/publicar.ps1:23-26,91-98`) | Es el artefacto: no usa datos de la aplicación |
| Analista (uso real) | Equipo Windows del analista, sin SDK ni Visual Studio; `win-x64` (`tools/publicar.ps1:4-9,60`) | Manual: copiar el zip, descomprimir en una carpeta local y ejecutar `FonPrebel.exe` (`tools/publicar.ps1:100-101`; `publicar.bat:32-33`) | `%LOCALAPPDATA%\FonPrebel` (base, bitácoras, perfil de Edge y `Salida/`), más los `.xlsx` en sus rutas configuradas |

> Inferred: la máquina destino no requiere permisos de administrador porque `AppPaths` crea las carpetas bajo `%LOCALAPPDATA%` al consultarlas y el script de publicación no instala nada en el sistema (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:9-10,57-62,118-122`; `tools/publicar.ps1:57-76`).

La versión mínima de Windows y la modalidad de despliegue definitiva (portable, MSI, MSIX u otra) aún no están decididas (`Specs/especificacion-fon-prebel.md:2206-2213`).

## Flujo de publicación (release)

1. `publicar.bat` verifica que el comando `dotnet` exista; si falta, termina con error (`publicar.bat:10-20`).
2. `tools/publicar.ps1` cierra cualquier proceso `FonPrebel` en ejecución porque una instancia viva bloquea `FonPrebel.dll` (`tools/publicar.ps1:28-34`).
3. Elimina la carpeta `publish\FonPrebel` y el zip anteriores antes de compilar, para no dejar un artefacto viejo si la publicación falla (`tools/publicar.ps1:36-45`).
4. Borra `src\FonPrebel\obj\Release` y `src\FonPrebel\bin\Release` para que el compilador no conserve la ruta absoluta de la máquina en el bloque de depuración (`tools/publicar.ps1:47-55`).
5. Ejecuta `dotnet publish src/FonPrebel/FonPrebel.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o publish\FonPrebel` (`tools/publicar.ps1:57-63`). No usa recorte (`PublishTrimmed`) ni archivo único (`tools/publicar.ps1:8-9`).
6. Verifica que exista `FonPrebel.exe` (`tools/publicar.ps1:65-68`) y que el runtime y SQLite nativo viajen dentro: exige `hostfxr.dll`, `coreclr.dll` y `e_sqlite3.dll` (`tools/publicar.ps1:70-76`).
7. Elimina los archivos `.pdb` de la carpeta publicada porque llevan la ruta absoluta de la máquina de desarrollo (`tools/publicar.ps1:78-86`).
8. Empaqueta todo en `publish\FonPrebel-win-x64.zip` con `Compress-Archive`, salvo que se pase `-NoZip` (`tools/publicar.ps1:91-98`; `publicar.bat:22`).
9. `publish/` está ignorado por git: es salida de compilación (`.gitignore:7`).

## Ejecución local (desarrollo)

- `run.bat` comprueba `dotnet`, ejecuta `tools\run-app.ps1` y, por omisión, compila `FonPrebel.sln` en Debug antes de abrir la aplicación; admite `-SkipBuild` (`run.bat:12-14,31`; `tools/run-app.ps1:12-14,29-41`).
- `global.json` fija el SDK `8.0.100` con `rollForward: latestMajor`, de modo que el proyecto `net8.0-windows` compila con el SDK 8 o con uno mayor instalado (`global.json:1-6`; `src/FonPrebel/FonPrebel.csproj:5`).
- `.config/dotnet-tools.json` fija `dotnet-ef` `8.0.33` para generar migraciones (`.config/dotnet-tools.json:4-12`).
- `ensayo.bat` es una herramienta de desarrollo: ejecuta `dotnet run --project tools\FonPrebel.Ensayo --configuration Release` con las rutas de los dos insumos; sin `--escribir` sólo informa qué escribiría y no modifica archivos (`ensayo.bat:1-14`; `tools/FonPrebel.Ensayo/Program.cs:5-25`). No se incluye en el publicado (`tools/publicar.ps1:23,60`).

## Datos en tiempo de ejecución

Todo se guarda bajo la raíz única del perfil de Windows del usuario que ejecuta la aplicación (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:15,56-74`):

| Ruta | Contenido | Evidencia |
|---|---|---|
| `%LOCALAPPDATA%\FonPrebel\Database\FonPrebel.db` | Base SQLite local | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:18,80`; `src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs:16,39` |
| `%LOCALAPPDATA%\FonPrebel\Logs\YYYY-MM-DD\ejecucion.log` | Bitácora de ejecución del día | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:21,36,54,97-101` |
| `%LOCALAPPDATA%\FonPrebel\Logs\YYYY-MM-DD\errores.log` | Bitácora de errores del día | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:39,103-104` |
| `%LOCALAPPDATA%\FonPrebel\Logs\YYYY-MM-DD\inconsistencias.log` | Bitácora de incongruencias de datos | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:42,106-108` |
| `%LOCALAPPDATA%\FonPrebel\Logs\<fecha>\execution.log`, `errors.log` | Nombres anteriores, sólo lectura en días previos (no se renombran) | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:44-51,110-116`; `src/FonPrebel/Infrastructure/FileStorage/LogFileCatalog.cs:12-44` |
| `%LOCALAPPDATA%\FonPrebel\Salida\` | Carpeta local de salida por defecto de informes y PDFs | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:23-24,86`; `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:32-37` |
| `%LOCALAPPDATA%\FonPrebel\Edge\Outlook\` | Perfil persistente de Microsoft Edge para Outlook web; no se borra al cerrar la aplicación | `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:26-33,88-94` |

- Al iniciar, la aplicación aplica las migraciones pendientes de EF Core con `context.Database.Migrate()`; nunca borra ni recrea la base (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:53-78`).
- Si la base no se puede preparar, se muestra el detalle al analista y la aplicación se cierra con código 1, sin borrar ni recrear el archivo (`src/FonPrebel/App.xaml.cs:136-146,190-206`).
- La instalación es portable (descomprimir y ejecutar): la carpeta de la aplicación no contiene datos y moverla no mueve la configuración ni el historial (`tools/publicar.ps1:4-6,100-101`; `src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:56-62`). No hay instalador `.msi`/`.msix` definido (`Specs/especificacion-fon-prebel.md:2210-2211`).

## CI/CD

No hay pipeline de CI en el repositorio: no existen `.github/workflows`, `azure-pipelines*`, `Jenkinsfile` ni otros archivos de flujo de trabajo versionados. `.atl/` es una caché local del registro de skills con su propio `.gitignore` que ignora todo, no un sistema de integración continua (`.atl/.gitignore:1`; `.atl/skill-registry.md:1-3`). La compilación, las pruebas y la publicación se ejecutan manualmente en la máquina de desarrollo.

## Rollback y respaldo

- **No hay artefacto anterior retenido**: `tools/publicar.ps1` borra `publish\FonPrebel` y `publish\FonPrebel-win-x64.zip` antes de compilar (`tools/publicar.ps1:36-45`). Volver a una versión anterior requiere republicar desde la revisión anterior del repositorio; el procedimiento no está documentado — `TBD (owner: TBD)`.
- **Las migraciones son de sólo avance**: la aplicación invoca `Database.Migrate()` al iniciar y no ejecuta migraciones `Down` (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:58-61`; `src/FonPrebel/Infrastructure/Database/Migrations/20261106210417_InitialCreate.cs:236-238`). Cómo revertir un esquema tras un despliegue fallido — `TBD (owner: TBD)`.
- **Respaldo de SQLite**: la política de respaldo y recuperación de la base local no está definida (`Specs/especificacion-fon-prebel.md:2195`) — `TBD (owner: TBD)`.
- **Respaldo del libro antes de escribir (único respaldo implementado)**: antes de escribir la PLANILLA se copia el archivo completo a una carpeta `Respaldo` junto al original con nombre `{nombre} - {aaaa-MM-dd HH-mm-ss}.xlsx` (sin pisar respaldos previos) y se verifica que el tamaño y el SHA-256 coincidan; si no coincide, no se escribe (`src/FonPrebel/Infrastructure/Excel/WorkbookBackup.cs:8-29,42-47`).

El procedimiento operativo de despliegue y reversión está en [deploy-and-rollback](../operations/deploy-and-rollback.md).

## Open questions

- Procedimiento de rollback a una versión anterior del ejecutable y retención de paquetes — `TBD (owner: TBD)`.
- Modalidad de despliegue definitiva (portable, MSI, MSIX u otra) y política de instalación en el equipo del analista — `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:2206-2213`).
- Firma de código del ejecutable y certificado a usar — `TBD (owner: TBD)`.
- Arquitectura objetivo de Windows y permisos de ejecución — `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:2212`).
- Política de respaldo y recuperación de la base SQLite (RPO/RTO) — `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:2195`).
