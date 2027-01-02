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

; Image support: ProgId used for Open with, per-extension OpenWithProgids entries,
; and a per-extension "Edit in Pixeller" verb. Default associations and UserChoice
; are never modified. On Windows 11 the verb may appear under "Show more options".
Root: HKA; Subkey: "Software\Classes\Pixeller.image"; ValueType: string; ValueName: ""; ValueData: "Pixeller Image"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Pixeller.image\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Pixeller.image\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages

; Applications registration makes Pixeller available under "Open with".
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".png"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".jpg"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".jpeg"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".bmp"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".gif"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".tif"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".tiff"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".svg"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".dds"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".webp"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".avif"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".heif"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".tga"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".pbm"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".qoi"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".dcm"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".dicom"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".pdf"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".ico"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\{#MyAppExeName}"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName}"; Flags: uninsdeletevalue; Tasks: editimages

; OpenWithProgids entries for supported image formats.
Root: HKA; Subkey: "Software\Classes\.png\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.jpg\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.jpeg\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.bmp\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.gif\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.tif\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.tiff\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.svg\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.dds\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.webp\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.avif\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.heif\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.tga\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.pbm\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.qoi\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.dcm\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.dicom\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.pdf\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\.ico\OpenWithProgids"; ValueType: string; ValueName: "Pixeller.image"; ValueData: ""; Flags: uninsdeletevalue; Tasks: editimages

; Per-extension "Edit in Pixeller" context-menu verbs; other applications' default
; "edit" verb is left untouched.
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.png\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.png\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.jpg\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.jpg\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.jpeg\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.jpeg\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.bmp\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.bmp\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.gif\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.gif\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tif\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tif\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tiff\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tiff\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.svg\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.svg\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.dds\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.dds\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.webp\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.webp\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.avif\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.avif\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.heif\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.heif\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tga\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tga\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.pbm\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.pbm\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.qoi\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.qoi\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.dcm\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.dcm\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.dicom\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.dicom\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.pdf\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.pdf\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.ico\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.ico\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages

; Adds a separate "Edit in Pixeller" verb; other applications' default "edit" verb is left untouched.
; On Windows 11 this verb may appear under "Show more options".
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\image\shell\edit.Pixeller"; ValueType: string; ValueName: ""; ValueData: "Edit in Pixeller"; Flags: uninsdeletekey; Tasks: editimages
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\image\shell\edit.Pixeller\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletevalue; Tasks: editimages
