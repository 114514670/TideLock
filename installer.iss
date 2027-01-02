; TideLock (Flutter) — Windows 标准安装包脚本 (Inno Setup 6)
; 支持 Windows 7 SP1 / 8 / 8.1 / 10 / 11（x64）
; 发布者：陈某人

#define MyAppName "TideLock"
#define MyAppFullName "TideLock 潮汐应用锁"
#ifndef MyAppVersion
  #define MyAppVersion "6.1.0"
#endif
#define MyAppPublisher "陈某人"
#define MyAppExeName "tide_lock.exe"
#ifndef ReleaseDir
  #define ReleaseDir "build\windows\x64\runner\Release"
#endif

[Setup]
; AppId 决定覆盖升级与卸载列表项识别，请勿与其他软件共用
AppId={{319D2B5F-73E8-4438-B0D2-DEA69EFED680}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppFullName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppCopyright=陈某人 · CYH与Hy4.1Flash制作
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppFullName}
VersionInfoProductName={#MyAppFullName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoTextVersion={#MyAppVersion}
DefaultDirName={autopf}\TideLock
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=dist
OutputBaseFilename=TideLock-{#MyAppVersion}-Setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
MinVersion=6.1
PrivilegesRequired=lowest
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
LicenseFile=LICENSE
UninstallDisplayIcon={app}\{#MyAppExeName}
SetupIconFile=windows\runner\resources\app_icon.ico
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "chinesesimplified"; MessagesFile: "installer\lang\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#ReleaseDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppFullName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#MyAppFullName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppFullName, '&', '&&')}}"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent
