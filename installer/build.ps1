# Genera el instalador ejecutable de Fon Prebel (S183 / T131).
#
# Un solo comando, desde la raiz del repositorio:
#   powershell -ExecutionPolicy Bypass -File installer/build.ps1
# y queda installer\out\FonPrebel-Setup-<version>.exe listo para compartir.
#
# Herramienta: Inno Setup 6 (ISCC.exe). Si no esta en la maquina, este mismo
# script lo instala con winget (JRSoftware.InnoSetup). La maquina de DESTINO no
# necesita Inno Setup ni .NET: solo recibe el .exe.
#
# Que hace, en orden:
#   1. Consigue ISCC (lo instala por winget si falta).
#   2. Lee la version de src/Fonprebel/Fonprebel.csproj (hoy 0.1.0). El numero del
#      instalador sale de ahi; no se escribe a mano en dos sitios.
#   3. Publica la aplicacion con tools/publicar.ps1 -NoZip: es el camino que ya usa
#      el proyecto para el publicado autocontenido win-x64 (sin recorte y sin
#      archivo unico, porque WPF no admite el recorte y conviene dejar a la vista
#      las librerias nativas de SQLite). La maquina de destino no necesita .NET.
#   4. Compila installer/Fonprebel.iss y deja el .exe en installer/out/ (ignorado
#      por git: el binario no se sube al repositorio).

param(
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'

$here = $PSScriptRoot
$root = Split-Path -Parent $here
$project = Join-Path $root 'src/Fonprebel/Fonprebel.csproj'
$publishDir = Join-Path $root 'publish/Fonprebel'
$iss = Join-Path $here 'Fonprebel.iss'
$outDir = Join-Path $here 'out'

function Find-Iscc {
    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path $candidate)) { return $candidate }
    }
    $command = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    return $null
}

$iscc = Find-Iscc
if (-not $iscc) {
    $winget = Get-Command 'winget.exe' -ErrorAction SilentlyContinue
    if (-not $winget) {
        throw @'
No se encontro Inno Setup (ISCC.exe) ni winget para instalarlo.
Instala Inno Setup 6 a mano en esta maquina de desarrollo:
  https://jrsoftware.org/isdl.php
La maquina de DESTINO no necesita Inno Setup: solo recibe el .exe que genera este script.
'@
    }
    Write-Host 'Inno Setup no esta instalado: se instala con winget (JRSoftware.InnoSetup)...'
    & $winget.Source install -e --id JRSoftware.InnoSetup --silent --accept-package-agreements --accept-source-agreements
    if ($LASTEXITCODE -ne 0) { throw 'winget no pudo instalar Inno Setup. Revisa los errores de arriba.' }
    $iscc = Find-Iscc
    if (-not $iscc) { throw 'Inno Setup se instalo pero no se encontro ISCC.exe en las rutas habituales.' }
}
Write-Host "Inno Setup: $iscc"

# La version manda desde el proyecto: un solo lugar donde se cambia.
[xml]$projectXml = Get-Content $project
$version = @($projectXml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ }) | Select-Object -First 1
if (-not $version) { throw "No se encontro <Version> en $project" }
$version = $version.Trim()
$parts = @($version.Split('.'))
while ($parts.Count -lt 4) { $parts += '0' }
$versionNumbers = ($parts | Select-Object -First 4) -join '.'
Write-Host "Version del proyecto: $version ($versionNumbers)"

# Paso 1: publicado autocontenido. tools/publicar.ps1 borra la carpeta y los
# intermedios de Release antes de publicar, y comprueba que el runtime viaje
# adentro (hostfxr.dll, coreclr.dll, e_sqlite3.dll).
& (Join-Path $root 'tools/publicar.ps1') -Configuration $Configuration -NoZip
if ($LASTEXITCODE -ne 0) { throw 'La publicacion fallo. Revisa los errores de arriba.' }
if (-not (Test-Path (Join-Path $publishDir 'FonPrebel.exe'))) {
    throw "No se genero el publicado esperado: $(Join-Path $publishDir 'FonPrebel.exe')"
}

# Paso 2: el instalador. Se limpia la salida anterior: un .exe viejo que
# sobrevive a una compilacion fallida termina siendo el que se entrega.
if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }

# Se compila en la carpeta temporal del sistema y despues se mueve a installer\out.
# Motivo (observado en esta maquina): cuando ISCC escribe el .exe directo en el
# escritorio, el vigilante de archivos (OneDrive/antivirus) abre el archivo
# mientras ISCC lo esta escribiendo y la compilacion aborta con
# "El proceso no tiene acceso al archivo porque esta siendo utilizado por otro
# proceso" (error 32). Escribir fuera de la carpeta vigilada y mover al final
# evita el bloqueo sin reintentos ni esperas.
$staging = Join-Path $env:TEMP ("fonprebel-setup-" + [guid]::NewGuid().ToString('N'))

Write-Host 'Compilando el instalador con Inno Setup...'
try {
    & $iscc "/DAppVersion=$version" "/DAppVersionNumbers=$versionNumbers" "/O$staging" $iss
    if ($LASTEXITCODE -ne 0) { throw 'La compilacion del instalador fallo. Revisa los errores de arriba.' }

    $built = Join-Path $staging "FonPrebel-Setup-$version.exe"
    if (-not (Test-Path $built)) { throw "No se genero el instalador esperado: $built" }

    $setup = Join-Path $outDir "FonPrebel-Setup-$version.exe"
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    Move-Item -Path $built -Destination $setup -Force
}
finally {
    if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
}

$bytes = (Get-Item $setup).Length
$sizeMb = [math]::Round(($bytes / 1MB), 1)
Write-Host ''
Write-Host "Instalador: $setup ($sizeMb MB, $bytes bytes)"
Write-Host 'En la maquina de destino: doble clic en ese .exe y seguir el asistente.'
