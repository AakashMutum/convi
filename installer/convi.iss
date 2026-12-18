; Per-user installer for convi. Built by .github/workflows/release.yml:
;   ISCC.exe /DAppVersion=0.1.0 /DSourceDir=<publish folder> installer\convi.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\convi"
#endif

[Setup]
AppId={{6B0F5C1E-7A3D-4C2B-9E8F-C0A1B2D3E4F5}
AppName=convi
AppVersion={#AppVersion}
AppPublisher=Aakash Singh Mutum
AppPublisherURL=https://github.com/AakashMutum/convi
DefaultDirName={localappdata}\Programs\convi
DefaultGroupName=convi
DisableProgramGroupPage=yes
DisableDirPage=yes
DisableReadyPage=yes
DisableWelcomePage=yes
PrivilegesRequired=lowest
OutputBaseFilename=convi-setup
SetupIconFile=..\src\Convi.App\Assets\convi.ico
UninstallDisplayIcon={app}\convi.exe
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
CloseApplications=yes

[Tasks]
Name: "startup"; Description: "Start convi with Windows (waits in the tray)"
Name: "contextmenu"; Description: "Add ""Convert with convi"" to the right-click menu"
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\convi"; Filename: "{app}\convi.exe"
Name: "{userdesktop}\convi"; Filename: "{app}\convi.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "convi"; ValueData: """{app}\convi.exe"" --tray"; Tasks: startup; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\*\shell\convi"; ValueType: string; ValueName: "MUIVerb"; ValueData: "Convert with convi"; Tasks: contextmenu; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\convi"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\convi.exe"",0"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\*\shell\convi"; ValueType: string; ValueName: "MultiSelectModel"; ValueData: "Player"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\*\shell\convi\command"; ValueType: string; ValueName: ""; ValueData: """{app}\convi.exe"" --wheel ""%1"""; Tasks: contextmenu
; Settings can switch these on later from inside convi, so always clean them up on uninstall.
Root: HKCU; Subkey: "Software\Classes\*\shell\convi"; Flags: uninsdeletekey dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "convi"; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\convi.exe"; Description: "Open convi"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{cmd}"; Parameters: "/c taskkill /im convi.exe /f & taskkill /im convi-worker.exe /f"; Flags: runhidden; RunOnceId: "StopConvi"
