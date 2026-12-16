---
title: Despliegue y reversión
owner: TBD
sources:
  - publicar.bat
  - tools/publicar.ps1
  - tools/run-app.ps1
  - src/FonPrebel/FonPrebel.csproj
  - global.json
  - .gitignore
  - tests/FonPrebel.Tests/Delivery/DeliveryScriptTests.cs
verified: 07804d0
status: current
---

# Despliegue y reversión

Procedimiento operativo para generar el publicado y llevarlo a la máquina del analista, y qué hacer para volver atrás. El mapa de entornos, el diagrama de despliegue y la tabla de datos en tiempo de ejecución están en [Despliegue](../architecture/deployment.md); este documento no los repite.

No hay pipeline de CI: en el repositorio no hay flujos de trabajo versionados y `.atl/` es una caché local del registro de skills, ignorada por su `.gitignore` (`.atl/.gitignore:1`), no un sistema de integración continua (ver [Despliegue](../architecture/deployment.md#cicd)). La publicación es manual con los scripts del repositorio (`publicar.bat:1-35`; `tools/publicar.ps1:1-13`).

## Desplegar

1. **Máquina de publicación con SDK de .NET.** `publicar.bat` comprueba que exista el comando `dotnet`; si falta, muestra el mensaje y termina con código 1 (`publicar.bat:10-20`). El SDK sigue lo declarado en `global.json` (`global.json:1-6`). La máquina de destino no necesita SDK ni Visual Studio (`tools/publicar.ps1:4-6`; `publicar.bat:15-16`).

2. **Generar el publicado** desde la raíz del repositorio:

   ```bat
   publicar.bat
   ```

   `publicar.bat` ejecuta `powershell -NoProfile -ExecutionPolicy Bypass -File tools\publicar.ps1` con los mismos argumentos (`publicar.bat:22`). También se puede invocar directamente:

   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/publicar.ps1
   powershell -ExecutionPolicy Bypass -File tools/publicar.ps1 -NoZip
   ```

   Opciones: `-Configuration` (por omisión `Release`) y `-NoZip` (`tools/publicar.ps1:11-18`).

3. **Qué hace el script** (el mismo `tools/publicar.ps1`):

   - cierra cualquier instancia viva de `FonPrebel`, porque bloquea `FonPrebel.dll` (`tools/publicar.ps1:28-34`);
   - elimina la carpeta `publish\FonPrebel` y el zip anteriores antes de compilar, para que una publicación fallida no deje un artefacto viejo con aspecto de actual (`tools/publicar.ps1:36-45`);
   - borra `src/FonPrebel/obj/Release` y `src/FonPrebel/bin/Release` para que el compilador no conserve la ruta absoluta de la máquina de desarrollo en el bloque de depuración (`tools/publicar.ps1:47-55`);
   - ejecuta `dotnet publish src/FonPrebel/FonPrebel.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o publish/FonPrebel` (`tools/publicar.ps1:57-63`); no usa recorte ni archivo único (`tools/publicar.ps1:8-9`);
   - exige que exista `FonPrebel.exe` (`tools/publicar.ps1:65-68`);
   - exige que el runtime y SQLite nativo viajen dentro: `hostfxr.dll`, `coreclr.dll` y `e_sqlite3.dll` (`tools/publicar.ps1:70-76`);
   - quita todos los `.pdb` de la carpeta publicada, porque llevan la ruta absoluta y el usuario de la máquina de desarrollo (`tools/publicar.ps1:78-86`);
   - comprime el contenido de `publish\FonPrebel\` en `publish\FonPrebel-win-x64.zip`, salvo `-NoZip` (`tools/publicar.ps1:91-98`);
   - deja como resultado `publish\FonPrebel\` (carpeta lista para ejecutar) y `publish\FonPrebel-win-x64.zip` (`publicar.bat:5-6,31-33`; `tools/publicar.ps1:23-26`).

4. **Distribuir**: copiar el zip por el medio que autorice TI, descomprimirlo en una carpeta local del equipo del analista y ejecutar `FonPrebel.exe` (`tools/publicar.ps1:100-101`; `publicar.bat:32-33`). `publish/` está ignorado por git: es salida de compilación, no se versiona (`.gitignore:8`; `tests/FonPrebel.Tests/Delivery/DeliveryScriptTests.cs:58-66`).

La firma de código, el formato de instalador definitivo (portable, MSI, MSIX u otro) y los requisitos exactos de la máquina de destino no están decididos en el código — `TBD (owner: TBD)` (ver [Despliegue](../architecture/deployment.md)).

## Verificar

**Al publicar (automático en el script y en las pruebas de entrega):**

- El script falla si falta `FonPrebel.exe` o cualquiera de los tres archivos nativos (`tools/publicar.ps1:65-76`), o si `dotnet publish` devuelve un código distinto de cero (`tools/publicar.ps1:60-63`).
- `tests/FonPrebel.Tests/Delivery/DeliveryScriptTests.cs` comprueba que `tools/publicar.ps1` conserve `--self-contained true`, `-r win-x64`, los tres archivos nativos, `-p:DebugType=None`, la limpieza de `obj/Release` y el borrado de `*.pdb` (`:14-42`); que ningún script de entrega llame a `timeout` sin ruta absoluta (`:44-56`); que `publish/` siga ignorado (`:58-66`); y, si existe un publicado en disco, que el zip coincida con la carpeta, lleve los archivos nativos y no contenga `.cs`, `.pdb`, `/obj/` ni `/bin/` (`:68-108`).
- Ejecutar la suite con `dotnet test FonPrebel.sln --nologo` (ver [Ejecución local](local-setup.md)).

**En el equipo del analista (después de descomprimir):**

- No hay health check ni tablero de despliegue: la aplicación es de escritorio (`src/FonPrebel/FonPrebel.csproj:4-12`). La verificación es ejecutar `FonPrebel.exe`, ver la ventana principal y confirmar en la bitácora del día que `ejecucion.log` registró `Aplicación iniciada — versión …` (`src/FonPrebel/App.xaml.cs:133`; rutas de bitácoras en [Ejecución local](local-setup.md)).
- Si la base no se puede preparar, la aplicación muestra `Base de datos no disponible` y se cierra con código 1 sin borrar ni recrear el archivo (`src/FonPrebel/App.xaml.cs:138-146,194-206`); seguir [La base de datos local no está disponible](runbooks/base-datos-no-disponible.md).

## Revertir

Lo que el código permite afirmar:

- **No hay artefacto anterior retenido por el script**: `tools/publicar.ps1` borra la carpeta y el zip de `publish\` antes de compilar (`tools/publicar.ps1:36-45`). El repositorio no guarda paquetes de versiones anteriores.

  > Inferred: volver a una versión anterior exige republicar desde una revisión anterior del repositorio con `publicar.bat`; el repositorio no documenta un procedimiento, una retención de paquetes ni un número de versión para elegir la revisión.

- **La aplicación no revierte el esquema**: al iniciar ejecuta `Database.Migrate()` una sola vez (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:53-66`); no hay código que ejecute migraciones de bajada ni que borre o recree la base (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:9-10,67-78`). Si una versión nueva migró la base, qué hacer para volver a una anterior sobre esa misma base es `TBD (owner: TBD)`.

- **No hay política de respaldo de la base SQLite** definida en el código ni en los scripts (`TBD (owner: TBD)`; ver [Requisitos no funcionales](../architecture/nfr.md)). El respaldo verificado que sí existe es el de la PLANILLA antes de escribirla, y se usa al descartar una corrida cancelada, no para revertir un despliegue (ver [Lote atascado en ejecución](runbooks/lote-interrumpido.md)).

- **Los datos no viven en la carpeta de la aplicación**: la aplicación es portable y los datos quedan en `%LOCALAPPDATA%\FonPrebel` (`src/FonPrebel/Infrastructure/FileStorage/AppPaths.cs:15,57-62,80-94`; `tools/publicar.ps1:4-6,100-101`). Reemplazar la carpeta de la aplicación no borra base, configuración ni bitácoras; tampoco las revierte.

Pasos concretos de reversión (qué revisión usar, cómo reemplazar el ejecutable, qué hacer si el esquema ya cambió, quién aprueba): `TBD (owner: TBD)` — ver **Open questions**.

## Open questions

- Procedimiento de reversión del ejecutable a una versión anterior, revisión a usar y retención de paquetes — `TBD (owner: TBD)` (el script borra el publicado anterior: `tools/publicar.ps1:36-45`).
- Compatibilidad de una versión anterior con una base SQLite migrada por una posterior y procedimiento de reversión de esquema — `TBD (owner: TBD)` (`src/FonPrebel/Infrastructure/Database/DatabaseStartupService.cs:53-66`).
- Política de respaldo y recuperación de la base SQLite (RPO/RTO) — `TBD (owner: TBD)` (ver [Requisitos no funcionales](../architecture/nfr.md)).
- Modalidad de despliegue definitiva (portable, instalador MSI/MSIX u otra), firma de código y requisitos de Windows/Edge del equipo destino — `TBD (owner: TBD)` (ver [Despliegue](../architecture/deployment.md)).
- Quién autoriza la copia del paquete a la máquina del analista y por qué medio — `TBD (owner: TBD)`.
