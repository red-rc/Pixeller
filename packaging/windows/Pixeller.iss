; Pixeller Windows installer (Inno Setup 6)
;
; Build from the repository root, for example:
;   ISCC.exe /DAppVersion=0.4.3 /DSourceDir="<abs path to publish output>" packaging\windows\Pixeller.iss

#define MyAppName "Pixeller"
#define MyAppPublisher "Pixeller"
#define MyAppExeName "Pixeller.exe"

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\..\output\win-x64"
#endif

[Setup]
; Stable per-application identifier used by Windows for upgrades and Add/Remove Programs.
; Never regenerate or change this GUID: doing so breaks in-place upgrades and leaves duplicate entries.
AppId={{E7CF5DD9-0AC2-455C-853D-BCCBF57C8075}
AppName={#MyAppName}
AppVersion={#AppVersion}
AppVerName={#MyAppName} {#AppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
AppendDefaultDirName=yes
DisableDirPage=no
UsePreviousAppDir=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
ChangesAssociations=yes
SetupIconFile=..\..\Pixeller.Desktop\logo.ico
UninstallDisplayIcon={app}\logo.ico
OutputDir=..\..\output
OutputBaseFilename=Pixeller-{#AppVersion}-win-x64-Setup
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "settings.json"; Flags: ignoreversion recursesubdirs createallsubdirs
; Fresh installs get default settings; upgrades and uninstalls keep the user's settings.json.
Source: "{#SourceDir}\settings.json"; DestDir: "{app}"; Flags: onlyifdoesntexist uninsneveruninstall
; Application icon shipped next to the executable for the uninstall entry.
Source: "..\..\Pixeller.Desktop\logo.ico"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Tasks]
; All optional tasks are enabled by default and can be unticked individually.
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional tasks:"
Name: "associatepxd"; Description: "Associate .pxd files with Pixeller"; GroupDescription: "File associations:"
Name: "editimages"; Description: "Add ""Edit in Pixeller"" to the image context menu"; GroupDescription: "File associations:"

[Registry]
; HKA resolves to HKLM for this per-machine (administrative) install; class
; registrations live under Software\Classes.
; .pxd is Pixeller's planned document format. The association is a placeholder:
; launching a .pxd file opens Pixeller's normal start view until the format is implemented.
Root: HKA; Subkey: "Software\Classes\.pxd\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.pxd"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associatepxd
Root: HKA; Subkey: "Software\Classes\Pixeller.pxd"; ValueType: string; ValueName: ""; ValueData: "Pixeller Document"; Flags: uninsdeletekey; Tasks: associatepxd
Root: HKA; Subkey: "Software\Classes\Pixeller.pxd\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletevalue; Tasks: associatepxd
Root: HKA; Subkey: "Software\Classes\Pixeller.pxd\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: associatepxd
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".pxd"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associatepxd

; Adds a separate "Edit in Pixeller" verb; other applications' default "edit" verb is left untouched.
; On Windows 11 this verb may appear under "Show more options".
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\image\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\image\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
