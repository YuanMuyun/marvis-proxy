; Inno Setup script for Marvis Proxy
#ifndef MyAppVersion
  #define MyAppVersion "1.5.11"
#endif
#define MyAppName "Marvis Proxy"
#define MyAppPublisher "Marvis Proxy contributors"
#define MyAppExeName "MarvisProxy.exe"

[Setup]
SetupIconFile=..\gui\marvis.ico
AppId={{7C3D5B1A-9E42-4F6B-8A1D-2C5E7F9A3B61}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\MarvisProxy
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\dist
OutputBaseFilename=MarvisProxy-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\dist\MarvisProxy.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\server\server.mjs"; DestDir: "{app}\server"; Flags: ignoreversion
Source: "..\server\browser-login.mjs"; DestDir: "{app}\server"; Flags: ignoreversion
Source: "..\runtime\node.exe"; DestDir: "{app}\runtime"; Flags: ignoreversion
Source: "..\vendor\marvis-plugin\*"; DestDir: "{app}\vendor\marvis-plugin"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\vendor\mihomo\*"; DestDir: "{app}\vendor\mihomo"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}\server"
Type: filesandordirs; Name: "{app}\runtime"
Type: filesandordirs; Name: "{app}\vendor"

