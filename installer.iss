; TideLock (Flutter) — Windows 标准安装包脚本 (Inno Setup 6)
; 支持 Windows 7 SP1 / 8 / 8.1 / 10 / 11（x64）
; 发布者：陈某人
; v6.1.0：加入已安装版本检测与「更新」向导、清理旧版 C# 自写卸载器残留

#define MyAppName "TideLock"
#define MyAppFullName "TideLock 潮汐应用锁"
#define MyAppGuid "319D2B5F-73E8-4438-B0D2-DEA69EFED680"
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
UninstallDisplayName={#MyAppFullName} {#MyAppVersion}
UninstallDisplayIcon={app}\{#MyAppExeName}
SetupIconFile=windows\runner\resources\app_icon.ico
CloseApplications=yes
RestartApplications=no
; 不设置 AppModifyPath：Windows「应用和功能」只提供「卸载」（unins000.exe），
; 不会把「修改」指向安装程序，避免误触发安装向导。

[Languages]
Name: "chinesesimplified"; MessagesFile: "installer\lang\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#ReleaseDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "LICENSE"; DestDir: "{app}"; Flags: ignoreversion

; 旧版 C# 自写安装器把自身复制为 uninstall.exe；无参数双击它会直接进入安装向导。
; 升级覆盖时优先移除，确保目录内只剩 Inno 的 unins000.exe 作为唯一卸载入口。
[InstallDelete]
Type: files; Name: "{app}\uninstall.exe"

[Icons]
Name: "{group}\{#MyAppFullName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#MyAppFullName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppFullName, '&', '&&')}}"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent

[Code]
const
  UninstallBase = 'Software\Microsoft\Windows\CurrentVersion\Uninstall';

var
  UpdateMode: Boolean;
  IsSilentRun: Boolean;
  FoundAny: Boolean;
  BestVerStr: String;
  BestVerPacked: Int64;
  BestDir: String;

function IsSilentCommandLine: Boolean;
var
  I: Integer;
  S: String;
begin
  Result := False;
  for I := 1 to ParamCount do
  begin
    S := UpperCase(ParamStr(I));
    if (S = '/SILENT') or (S = '/VERYSILENT') or (S = '/SUPPRESSMSGBOXES') then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

function ParseVersion(const S: String; var Packed: Int64): Boolean;
var
  T: String;
  P: Integer;
begin
  T := Trim(S);
  if (Length(T) > 0) and ((T[1] = 'v') or (T[1] = 'V')) then
    Delete(T, 1, 1);
  P := Pos('-', T);
  if P > 0 then
    T := Copy(T, 1, P - 1);
  Result := StrToVersion(T, Packed);
  if not Result then
    Packed := 0;
end;

procedure InspectUninstallRoot(const RootKey: Integer; const BaseKey: String);
var
  Names: TArrayOfString;
  I: Integer;
  FullKey, DisplayName, VerStr, DirStr, UninstStr: String;
  Packed: Int64;
begin
  if not RegGetSubkeyNames(RootKey, BaseKey, Names) then
    Exit;
  for I := 0 to GetArrayLength(Names) - 1 do
  begin
    FullKey := BaseKey + '\' + Names[I];
    if not RegQueryStringValue(RootKey, FullKey, 'DisplayName', DisplayName) then
      Continue;
    if Pos('TideLock', DisplayName) = 0 then
      Continue;

    VerStr := '';
    RegQueryStringValue(RootKey, FullKey, 'DisplayVersion', VerStr);
    DirStr := '';
    RegQueryStringValue(RootKey, FullKey, 'InstallLocation', DirStr);
    UninstStr := '';
    RegQueryStringValue(RootKey, FullKey, 'UninstallString', UninstStr);
    if (DirStr = '') and (UninstStr <> '') then
      DirStr := ExtractFileDir(RemoveQuotes(UninstStr));

    if not FoundAny or (ParseVersion(VerStr, Packed) and (Packed > BestVerPacked)) then
    begin
      if not ParseVersion(VerStr, Packed) then
        Packed := 0;
      FoundAny := True;
      BestVerPacked := Packed;
      BestVerStr := VerStr;
      BestDir := DirStr;
    end;
    Log(Format('TideLock uninstall entry: key=%s ver=%s dir=%s', [FullKey, VerStr, DirStr]));
  end;
end;

procedure DetectExistingInstallation;
begin
  FoundAny := False;
  BestVerStr := '';
  BestVerPacked := 0;
  BestDir := '';
  InspectUninstallRoot(HKCU, UninstallBase);
  InspectUninstallRoot(HKLM64, UninstallBase);
  InspectUninstallRoot(HKLM32, UninstallBase);
end;

function InitializeSetup: Boolean;
var
  NewPacked: Int64;
  Msg: String;
  Answer, DummyCode: Integer;
begin
  Result := True;
  UpdateMode := False;
  IsSilentRun := IsSilentCommandLine;
  DetectExistingInstallation;
  if not FoundAny then
    Exit;

  ParseVersion('{#MyAppVersion}', NewPacked);
  Log(Format('TideLock detected installed=%s latest=%s', [BestVerStr, '{#MyAppVersion}']));

  // 静默安装/卸载/自动发布场景不弹窗，直接按升级模式覆盖
  if IsSilentRun then
  begin
    UpdateMode := True;
    Exit;
  end;

  if BestVerPacked > NewPacked then
  begin
    Msg := '检测到本机已安装 TideLock ' + BestVerStr + '（高于此安装包的 {#MyAppVersion}）。' + #13#10 + #13#10 +
      '是否仍要将其更新/修复为 {#MyAppVersion}？' + #13#10 +
      '「否」= 直接打开已安装的应用　「取消」= 退出安装程序';
    Answer := MsgBox(Msg, mbConfirmation, MB_YESNOCANCEL or MB_DEFBUTTON3);
    if Answer = IDYES then
      UpdateMode := True
    else if Answer = IDNO then
    begin
      if BestDir <> '' then
        ShellExec('open', BestDir + '\{#MyAppExeName}', '', BestDir, SW_SHOWNORMAL, ewNoWait, DummyCode);
      Result := False;
    end
    else
      Result := False;
  end
  else if BestVerPacked = NewPacked then
  begin
    Msg := '检测到本机已安装 TideLock ' + BestVerStr + '（与当前安装包同为 {#MyAppVersion}）。' + #13#10 + #13#10 +
      '是否重新修复安装？' + #13#10 +
      '「否」= 直接打开已安装的应用　「取消」= 退出安装程序';
    Answer := MsgBox(Msg, mbConfirmation, MB_YESNOCANCEL or MB_DEFBUTTON3);
    if Answer = IDYES then
      UpdateMode := True
    else if Answer = IDNO then
    begin
      if BestDir <> '' then
        ShellExec('open', BestDir + '\{#MyAppExeName}', '', BestDir, SW_SHOWNORMAL, ewNoWait, DummyCode);
      Result := False;
    end
    else
      Result := False;
  end
  else
  begin
    Msg := '检测到本机已安装 TideLock ' + BestVerStr + '。' + #13#10 + #13#10 +
      '是否更新到 {#MyAppVersion}？' + #13#10 +
      '更新会保留你的主密码、锁定记录与全部加密数据。';
    Answer := MsgBox(Msg, mbInformation, MB_YESNO or MB_DEFBUTTON1);
    if Answer = IDYES then
      UpdateMode := True
    else
      Result := False;
  end;
end;

procedure InitializeWizard;
var
  ParamDir: String;
begin
  if not UpdateMode then
    Exit;

  WizardForm.Caption := '更新 {#MyAppFullName} {#MyAppVersion}';
  WizardForm.WelcomeLabel1.Caption := '更新 {#MyAppName}';
  WizardForm.WelcomeLabel2.Caption := '将把本机已安装的 TideLock ' + BestVerStr +
    ' 更新到 {#MyAppVersion}。' + #13#10 + '你的主密码、锁定记录与加密数据会完整保留。';
  WizardForm.FinishedHeadingLabel.Caption := '更新完成';
  WizardForm.FinishedLabel.Caption := '{#MyAppFullName} 已更新到 {#MyAppVersion}。';

  // 从旧版 C# 安装器升级时沿用其目录；显式 /DIR= 优先，避免产生两份安装
  ParamDir := ExpandConstant('{param:DIR}');
  if (ParamDir = '') and (BestDir <> '') and DirExists(BestDir) and
     ((WizardForm.PrevAppDir = '') or (not DirExists(WizardForm.PrevAppDir))) then
    WizardForm.DirEdit.Text := BestDir;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  // 更新模式下跳过目录选择，防止改目录导致双份安装
  if UpdateMode and (PageID = wpSelectDir) then
    Result := True;
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  if UpdateMode then
    Result := '更新项目：' + NewLine + Space + 'TideLock ' + BestVerStr +
      ' → {#MyAppVersion}' + NewLine + NewLine +
      '目标目录：' + NewLine + Space + ExpandConstant('{app}') + NewLine + NewLine +
      '数据保护：' + NewLine + Space + '主密码、锁定记录与加密文件将完整保留'
  else
    Result := MemoUserInfoInfo + NewLine + MemoDirInfo + NewLine + MemoTypeInfo + NewLine +
      MemoComponentsInfo + NewLine + MemoGroupInfo + NewLine + MemoTasksInfo;
end;

procedure CleanupLegacyCSharpInstaller;
var
  LegacyKey: String;
begin
  // 删除旧版 C# 自写安装器的卸载项，避免控制面板出现两条入口
  // （旧入口指向 uninstall.exe，卸载后会留下 Inno 的孤立卸载项，进而诱发异常）
  LegacyKey := UninstallBase + '\TideLock';
  RegDeleteKeyIncludingSubkeys(HKCU, LegacyKey);
  RegDeleteKeyIncludingSubkeys(HKLM64, LegacyKey);
  RegDeleteKeyIncludingSubkeys(HKLM32, LegacyKey);
  // 清理旧版自启动残留
  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'TideLock');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    CleanupLegacyCSharpInstaller;
end;

function InitializeUninstall: Boolean;
begin
  // 卸载只由 unins000.exe 执行，绝不调用安装程序
  Result := True;
end;
