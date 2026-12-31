; FloatingIsland Inno Setup Installer Script
; Build via: ISCC.exe /DMyAppVersion=2.4.3 /DPublishDir=..\publish\FloatingIsland-v2.4.3-win-x64 installer\FloatingIsland.iss

#ifndef MyAppVersion
  #define MyAppVersion "2.4.3"
#endif

#ifndef PublishDir
  #define PublishDir "..\publish\FloatingIsland-v" + MyAppVersion + "-win-x64"
#endif

#define MyAppName "FloatingIsland"
#define MyAppExeName "FloatingIsland.exe"
#define MyAppPublisher "FloatingIsland"
#define MyAppURL "https://github.com/Nam13999927/FloatingIsland"

[Setup]
AppId={{7B4E6D2F-9A3C-4E18-B2C5-1D8F4A6E9C02}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\publish
OutputBaseFilename=FloatingIsland-v{#MyAppVersion}-Setup
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
UninstallDisplayIcon={app}\{#MyAppExeName}
SetupIconFile=..\assets\logo\floatingisland-logo-pack\floatingisland.ico

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
const
  EVENT_MODIFY_STATE = $0002;
  APP_MUTEX_NAME = 'Local\FloatingIsland.SingleInstance';
  SHUTDOWN_EVENT_NAME = 'Local\FloatingIsland.ShutdownRequest';

function OpenEvent(dwDesiredAccess: DWORD; bInheritHandle: BOOL; lpName: string): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(hEvent: THandle): BOOL;
  external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(hObject: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';

function WaitForAppMutexClear(TimeoutMs: Integer): Boolean;
var
  Elapsed: Integer;
begin
  Elapsed := 0;
  while CheckForMutexes(APP_MUTEX_NAME) and (Elapsed < TimeoutMs) do
  begin
    Sleep(100);
    Elapsed := Elapsed + 100;
  end;
  Result := not CheckForMutexes(APP_MUTEX_NAME);
  if Result then
    Sleep(300);
end;

function TryCloseRunningFloatingIsland(var ErrorMsg: String): Boolean;
var
  hEvent: THandle;
  ResultCode: Integer;
begin
  ErrorMsg := '';
  if not CheckForMutexes(APP_MUTEX_NAME) then
  begin
    Result := True;
    Exit;
  end;

  Log('FloatingIsland mutex detected; attempting graceful shutdown via named event.');
  hEvent := OpenEvent(EVENT_MODIFY_STATE, False, SHUTDOWN_EVENT_NAME);
  if hEvent <> 0 then
  begin
    SetEvent(hEvent);
    CloseHandle(hEvent);
    if WaitForAppMutexClear(5000) then
    begin
      Log('FloatingIsland exited gracefully.');
      Result := True;
      Exit;
    end;
    Log('Graceful shutdown timed out after 5000ms; falling back to taskkill.');
  end
  else
  begin
    Log('Graceful shutdown event not found (older version or restricted access); falling back to taskkill.');
  end;

  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /T /IM {#MyAppExeName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Log('taskkill exit code: ' + IntToStr(ResultCode));

  if WaitForAppMutexClear(3000) then
  begin
    Log('FloatingIsland closed after fallback.');
    Result := True;
    Exit;
  end;

  ErrorMsg :=
    'FloatingIsland is currently running (possibly with elevated privileges) and could not be closed automatically.' + #13#10 + #13#10 +
    'Please close all instances of FloatingIsland manually and run Setup again.';
  Result := False;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ErrorMsg: String;
begin
  if not TryCloseRunningFloatingIsland(ErrorMsg) then
    Result := ErrorMsg
  else
    Result := '';
end;

function InitializeUninstall(): Boolean;
var
  ErrorMsg: String;
begin
  if not TryCloseRunningFloatingIsland(ErrorMsg) then
  begin
    if not UninstallSilent then
      MsgBox(ErrorMsg, mbError, MB_OK);
    Result := False;
  end
  else
    Result := True;
end;
