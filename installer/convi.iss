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
Name: "contextmenu"; Description: "Add ""Convert with convi"" to the right-click menu (Windows asks for permission once)"
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\convi"; Filename: "{app}\convi.exe"
Name: "{userdesktop}\convi"; Filename: "{app}\convi.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "convi"; ValueData: """{app}\convi.exe"" --tray"; Tasks: startup; Flags: uninsdeletevalue
; Settings can switch these on later from inside convi, so always clean them up on uninstall.
Root: HKCU; Subkey: "Software\Classes\*\shell\convi"; Flags: uninsdeletekey dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "convi"; Flags: uninsdeletevalue dontcreatekey

[Run]
; Registers the right-click entry (installer\explorer-menu). On Windows 10, or if the
; permission prompt is declined, convi adds the classic entry instead.
Filename: "{app}\convi.exe"; Parameters: "--explorer-menu on"; Flags: runhidden waituntilterminated; Tasks: contextmenu; Check: not IsUpdate; StatusMsg: "Adding Convert with convi to the right-click menu..."
Filename: "{app}\convi.exe"; Description: "Open convi"; Flags: nowait postinstall skipifsilent
; An update started from inside convi (/update=1) runs silently: open convi again when it is done.
Filename: "{app}\convi.exe"; Parameters: "--updated"; Flags: nowait; Check: IsUpdate

[Code]
// convi's own update runs the installer with /update=1. The right-click entry is already
// registered then, so it is not registered again (that would ask for permission each time).
function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:update|0}') = '1';
end;

[UninstallRun]
Filename: "{cmd}"; Parameters: "/c taskkill /im convi.exe /f & taskkill /im convi-worker.exe /f"; Flags: runhidden; RunOnceId: "StopConvi"
Filename: "{app}\convi.exe"; Parameters: "--explorer-menu remove"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveMenu"
