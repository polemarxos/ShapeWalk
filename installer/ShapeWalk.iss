; Inno Setup for ShapeWalk.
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
AppId={{F8CB425C-93CA-410B-9A63-5524E71572C4}
AppName=ShapeWalk
AppVersion={#AppVersion}
AppVerName=ShapeWalk {#AppVersion}
AppPublisher=polemarxos
AppPublisherURL=https://polemarxos.github.io/app/shapewalk/
AppSupportURL=https://github.com/polemarxos/ShapeWalk/issues
DefaultDirName={autopf}\ShapeWalk
DefaultGroupName=ShapeWalk
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
UsePreviousPrivileges=yes
OutputDir=..\dist
OutputBaseFilename=ShapeWalk-Setup-{#AppVersion}
SetupIconFile=..\ShapeWalk\app.ico
UninstallDisplayIcon={app}\ShapeWalk.exe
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
; Files the app made itself.
Type: files; Name: "{app}\ShapeWalk*.old*"
Type: files; Name: "{app}\*.old.exe"
Type: filesandordirs; Name: "{app}\tools"
Type: filesandordirs; Name: "{app}\phone"
Type: files; Name: "{app}\settings.json"
Type: files; Name: "{app}\shapewalk.log*"
; "projects" stays: these are the user's own photos and models.

[Icons]
Name: "{group}\ShapeWalk"; Filename: "{app}\ShapeWalk.exe"
Name: "{group}\{cm:UninstallProgram,ShapeWalk}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\ShapeWalk"; Filename: "{app}\ShapeWalk.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\ShapeWalk.exe"; Description: "{cm:LaunchProgram,ShapeWalk}"; Flags: nowait postinstall skipifsilent
