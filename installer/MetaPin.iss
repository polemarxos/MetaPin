; Inno Setup for MetaPin.
; At the start it asks: install only for me (no administrator, in %LOCALAPPDATA%\Programs, the default)
; or for all users (administrator, in Program Files). Command line: /CURRENTUSER or /ALLUSERS.
; The app updates itself by replacing its files in this folder (it downloads the portable release file
; by its exact name, never the Setup), so in an all-users install the folder is made writable for users.
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\app"
#endif

[Setup]
AppId={{6B0D7C52-1E4F-4C8B-9A37-52E1C0D9A7F4}
AppName=MetaPin
AppVersion={#AppVersion}
AppVerName=MetaPin {#AppVersion}
AppPublisher=polemarxos
AppPublisherURL=https://polemarxos.github.io/app/metapin/
AppSupportURL=https://github.com/polemarxos/MetaPin/issues
DefaultDirName={autopf}\MetaPin
DefaultGroupName=MetaPin
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
UsePreviousPrivileges=yes
OutputDir=..\dist
OutputBaseFilename=MetaPin-Setup-{#AppVersion}
SetupIconFile=..\MetaPin\app.ico
UninstallDisplayIcon={app}\MetaPin.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no

[Languages]
#if FileExists(CompilerPath + "Languages\Unofficial\Greek.isl")
Name: "greek"; MessagesFile: "compiler:Languages\Unofficial\Greek.isl"
#elif FileExists(CompilerPath + "Languages\Greek.isl")
Name: "greek"; MessagesFile: "compiler:Languages\Greek.isl"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Dirs]
; Self-update writes here, also in an all-users install.
Name: "{app}"; Permissions: users-modify

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[UninstallDelete]
; Files the app made itself. The backups folder (originals for undo) stays.
Type: files; Name: "{app}\MetaPin*.old*"
Type: files; Name: "{app}\*.old.exe"
Type: filesandordirs; Name: "{app}\tools"
Type: filesandordirs; Name: "{app}\tools.old"
Type: filesandordirs; Name: "{app}\map-cache"

[Icons]
Name: "{group}\MetaPin"; Filename: "{app}\MetaPin.exe"
Name: "{group}\{cm:UninstallProgram,MetaPin}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\MetaPin"; Filename: "{app}\MetaPin.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\MetaPin.exe"; Description: "{cm:LaunchProgram,MetaPin}"; Flags: nowait postinstall skipifsilent
