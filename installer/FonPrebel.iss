; Instalador de Fon Prebel (S183 / T131).
;
; Asistente clasico de Inno Setup: pagina de bienvenida, carpeta de destino,
; tareas (acceso directo en el escritorio), boton Instalar, pagina de progreso
; con su barra y su leyenda de estado, y desinstalador propio (unins000.exe).
;
; No compila ni publica nada: toma la carpeta que deja tools/publicar.ps1
; (publicado autocontenido win-x64) y la empaqueta en un unico .exe. Eso lo hace
; installer/build.ps1, que es el camino documentado.
;
; Los datos de la aplicacion viven en %LOCALAPPDATA%\FonPrebel y el instalador
; no los toca: ni al instalar, ni al actualizar, ni al desinstalar. La base
; SQLite la crea la aplicacion sola en %LOCALAPPDATA%\FonPrebel\Database en el
; primer arranque; SQLite viaja embebido en el publicado (e_sqlite3.dll), asi
; que no hay que instalar nada aparte.
;
; OJO: este archivo va en UTF-8 CON BOM. Inno Setup lee el script como ANSI
; cuando no lleva BOM y los acentos salen rotos en el asistente.

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

#ifndef AppVersionNumbers
  #define AppVersionNumbers "0.1.0.0"
#endif

#ifndef PublishDir
  #define PublishDir "..\publish\FonPrebel"
#endif

#define AppName "Fon Prebel"
#define AppExe "FonPrebel.exe"

[Setup]
; AppId fijo: es lo que hace que una version nueva actualice la instalacion
; existente en vez de quedar como dos programas distintos.
AppId={{B7C4E2A1-5D3F-4A6B-9C8D-2E1F0A3B4C5D}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersionNumbers}
VersionInfoProductVersion={#AppVersionNumbers}
VersionInfoDescription={#AppName} - Instalador
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}

; Instalacion por usuario, SIN administrador: la carpeta va a los programas del
; usuario (%LOCALAPPDATA%\Programs\Fon Prebel) y el instalador nunca pide UAC.
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

SetupIconFile=..\src\Fonprebel\Assets\iconoapp.ico
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
OutputDir=out
OutputBaseFilename=FonPrebel-Setup-{#AppVersion}

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
; Marcada por defecto, como pidio el analista (S183).
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce

[Files]
; El publicado autocontenido completo: FonPrebel.exe, runtime de .NET y
; e_sqlite3.dll (SQLite embebido: no hay que instalar nada aparte). La leyenda
; de la barra durante esta copia la pone [Code] (StatusCopy), porque [Files] no
; admite StatusMsg.
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
; El orden y los AfterInstall son la leyenda de estado de la barra: primero el
; acceso directo del Menu Inicio, luego el del escritorio (si la casilla esta
; marcada) y al final el del desinstalador, que es el ultimo trabajo antes de
; que Inno Setup escriba el desinstalador.
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\{#AppExe}"; BeforeInstall: StatusShortcuts
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; IconFilename: "{app}\{#AppExe}"; Tasks: desktopicon
Name: "{group}\Desinstalar {#AppName}"; Filename: "{uninstallexe}"; AfterInstall: StatusRegisteringUninstaller

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
var
  RequirementWarning: String;
  CurrentStatus: String;

function EdgePresent(): Boolean;
var
  Found: String;
begin
  { Edge queda en Program Files (x86) y anuncia su ruta en App Paths. Se mira
    todo lo que se puede mirar sin ejecutar nada. }
  Result :=
    FileExists(ExpandConstant('{pf32}\Microsoft\Edge\Application\msedge.exe')) or
    FileExists(ExpandConstant('{pf}\Microsoft\Edge\Application\msedge.exe')) or
    RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe', '', Found) or
    RegQueryStringValue(HKCU, 'SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe', '', Found);
end;

procedure SetStatus(const Text: String);
begin
  CurrentStatus := Text;
  WizardForm.StatusLabel.Caption := Text;
  WizardForm.Refresh;
  Log('Estado: ' + Text);
end;

{ Inno Setup pinta su propia leyenda ("Extrayendo archivos...") al empezar a
  copiar. Se vuelve a poner la nuestra en cada avance para que la barra diga
  qué se está instalando, que es lo que pidió el analista. }
procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
begin
  if (CurrentStatus <> '') and (WizardForm.StatusLabel.Caption <> CurrentStatus) then
    WizardForm.StatusLabel.Caption := CurrentStatus;
end;

procedure CheckRequirements();
begin
  RequirementWarning := '';
  { Windows de 64 bits: ArchitecturesAllowed ya impide que el asistente arranque
    en un Windows de 32 bits; aqui se confirma y se anota en el registro. }
  if IsWin64 then
    Log('Requisitos: Windows de 64 bits: si.')
  else
    RequirementWarning := 'Este equipo no es Windows de 64 bits: Fon Prebel solo funciona en Windows x64.';
  if EdgePresent() then
    Log('Requisitos: Microsoft Edge: presente.')
  else
  begin
    Log('Requisitos: Microsoft Edge: no encontrado.');
    if RequirementWarning <> '' then
      RequirementWarning := RequirementWarning + ' ';
    RequirementWarning := RequirementWarning +
      'No se encontró Microsoft Edge: la aplicación lo necesita para automatizar el envío de correos por Outlook. La instalación continúa; instale Microsoft Edge antes de usar el envío.';
  end;
end;

procedure StatusCopy();
begin
  SetStatus('Copiando la aplicación (Fon Prebel {#AppVersion})...');
end;

procedure StatusShortcuts();
begin
  SetStatus('Creando accesos directos...');
end;

procedure StatusRegisteringUninstaller();
begin
  SetStatus('Registrando el desinstalador...');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
  begin
    SetStatus('Verificando requisitos...');
    CheckRequirements();
    { La comprobación tarda milisegundos. Sin esta pausa el paso no llega a
      verse en la barra de progreso, que es justo lo que pidió el analista. }
    Sleep(600);
    StatusCopy();
  end;
  if CurStep = ssPostInstall then
  begin
    if RequirementWarning <> '' then
    begin
      Log('Aviso: ' + RequirementWarning);
      WizardForm.FinishedLabel.Caption := WizardForm.FinishedLabel.Caption + #13#10#13#10 + 'Aviso: ' + RequirementWarning;
    end;
  end;
end;
