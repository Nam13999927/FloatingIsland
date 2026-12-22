; FloatingIsland Inno Setup Installer Script
; Build via: ISCC.exe /DMyAppVersion=1.0.2 /DPublishDir=..\publish\FloatingIsland-v1.0.2-win-x64 installer\FloatingIsland.iss

#ifndef MyAppVersion
  #define MyAppVersion "1.0.2"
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
RestartApplications=yes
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
