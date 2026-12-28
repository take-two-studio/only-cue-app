; The Windows installer (spec W7, #928). Built by windows/scripts/installer.ps1, which
; passes the {#...} values. Needs Inno Setup 7.

[Setup]
; Windows finds the installed copy by this id. Never change it for OnlyCue.
AppId={{{#AppId}}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=chienchuanw
AppPublisherURL=https://github.com/take-two-studio/only-cue-app
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\OnlyCue.exe
; For the current user only, so no administrator password.
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; AppIsRunning below asks the user to close the app. Inno Setup's own page offers to
; close it for them, which could lose unsaved work.
CloseApplications=no
; Tells File Explorer to reread the file types.
ChangesAssociations=yes
ShowLanguageDialog=auto
WizardStyle=modern
SetupIconFile=..\OnlyCue.App\Assets\OnlyCue.ico
Compression=lzma2
SolidCompression=yes
OutputDir={#Output}
OutputBaseFilename=OnlyCue-{#AppVersion}-Setup

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh"; MessagesFile: "compiler:Languages\ChineseTraditional.isl"

[CustomMessages]
en.AppRunning=OnlyCue is running. Save your work and close OnlyCue, then try again.
zh.AppRunning=OnlyCue 正在執行。請先儲存並關閉 OnlyCue，然後再試一次。

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Registry]
; Per user, like the app. Opens a double-clicked document (#933).
Root: HKA; Subkey: "Software\Classes\{#Extension}"; ValueType: string; ValueData: "{#FileType}"; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKA; Subkey: "Software\Classes\{#Extension}\OpenWithProgids"; ValueType: string; ValueName: "{#FileType}"; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKA; Subkey: "Software\Classes\{#FileType}"; ValueType: string; ValueData: "OnlyCue Document"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\{#FileType}\DefaultIcon"; ValueType: string; ValueData: "{app}\OnlyCue.exe,0"
Root: HKA; Subkey: "Software\Classes\{#FileType}\shell\open\command"; ValueType: string; ValueData: """{app}\OnlyCue.exe"" ""%1"""

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\OnlyCue.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\OnlyCue.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\OnlyCue.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
{ Windows does not let anyone write to the file of a running program. }
function AppIsRunning: Boolean;
var
  Path: String;
begin
  Result := False;
  Path := ExpandConstant('{app}\OnlyCue.exe');
  if FileExists(Path) then
    try
      TFileStream.Create(Path, fmOpenReadWrite or fmShareExclusive).Free;
    except
      Result := True;
    end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if AppIsRunning then
    Result := CustomMessage('AppRunning');
end;

function InitializeUninstall: Boolean;
begin
  Result := not AppIsRunning;
  if not Result then
    SuppressibleMsgBox(CustomMessage('AppRunning'), mbError, MB_OK, IDOK);
end;
