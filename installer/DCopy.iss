#define AppName "DCopy"
#define AppPublisher "wbbb0"
#define AppExeName "DCopy.exe"
#ifndef AppVersion
#define AppVersion "0.0.0-dev"
#endif
#ifndef SourceDir
#define SourceDir "..\artifacts\publish\win-x64"
#endif
#ifndef OutputDir
#define OutputDir "..\artifacts\installer"
#endif

[Setup]
AppId={{C6C9D948-BA93-4BC1-88EA-93D7CC6D9D98}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir={#OutputDir}
OutputBaseFilename=DCopy-Setup-{#AppVersion}-win-x64
Compression=lzma2/fast
ChangesAssociations=yes
SolidCompression=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#AppExeName}
CloseApplications=yes
RestartApplications=no
WizardStyle=modern
SetupIconFile=..\Assets\ClipboardApp.ico

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "startup"; Description: "登录 Windows 时自动启动 DCopy"; Flags: unchecked
#ifdef Signer
Name: "modern"; Description: "使用 Windows 11 简化右键菜单（失败时使用经典菜单）"; MinVersion: 10.0.22000
Name: "modern\trust"; Description: "信任 DCopy 自签名证书（本机所有用户，需要管理员权限）"; Flags: unchecked dontinheritcheck; MinVersion: 10.0.22000
#endif

[Files]
Source: "shell\Register.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Registry]
#define MenuKey "Software\Classes\AllFilesystemObjects\shell\DCopy"
Root: HKCU; Subkey: "{#MenuKey}"; ValueType: string; ValueName: "MUIVerb"; ValueData: "DCopy"; Flags: uninsdeletekey
Root: HKCU; Subkey: "{#MenuKey}"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#AppExeName}"",0"
Root: HKCU; Subkey: "{#MenuKey}"; ValueType: string; ValueName: "SubCommands"; ValueData: ""
Root: HKCU; Subkey: "{#MenuKey}"; ValueType: string; ValueName: "MultiSelectModel"; ValueData: "Single"
Root: HKCU; Subkey: "{#MenuKey}\shell\01all"; ValueType: string; ValueName: "MUIVerb"; ValueData: "复制全部内容"
Root: HKCU; Subkey: "{#MenuKey}\shell\01all\command"; ValueType: string; ValueData: """{app}\{#AppExeName}"" --all ""%1"""
Root: HKCU; Subkey: "{#MenuKey}\shell\02git"; ValueType: string; ValueName: "MUIVerb"; ValueData: "仅复制 Git 修改"
Root: HKCU; Subkey: "{#MenuKey}\shell\02git\command"; ValueType: string; ValueData: """{app}\{#AppExeName}"" --git ""%1"""

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Launch {#AppName}"; Flags: nowait postinstall skipifsilent

[Code]
#include "shell\Setup.iss"
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    ManageShell('Remove');
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'DCopy');
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'DirectoryCopy');
  end;
end;
