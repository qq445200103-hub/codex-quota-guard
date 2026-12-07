#ifndef ProjectRoot
  #define ProjectRoot ".."
#endif
#ifndef AppVersion
  #define AppVersion "0.1.3"
#endif
#ifndef AppFileVersion
  #define AppFileVersion "0.1.3.0"
#endif
#ifndef StageDir
  #define StageDir ProjectRoot + "\artifacts\public\CodexQuotaGuard-0.1.3"
#endif
#ifndef PackageOutputDir
  #define PackageOutputDir ProjectRoot + "\artifacts"
#endif

[Setup]
AppId={{E61C5D82-F4E7-4A30-8DC4-93C5EF71ACF1}
AppName=Codex 额度哨兵
AppVersion={#AppVersion}
AppPublisher=Codex Quota Guard
DefaultDirName={localappdata}\Programs\CodexQuotaGuard
DefaultGroupName=Codex 额度哨兵
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir={#PackageOutputDir}
OutputBaseFilename=CodexQuotaGuard-Setup-{#AppVersion}
SetupIconFile={#ProjectRoot}\assets\app.ico
UninstallDisplayIcon={app}\CodexQuotaGuard.exe
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
WizardSizePercent=110
CloseApplications=yes
CloseApplicationsFilter=CodexQuotaGuard.exe
RestartApplications=no
Uninstallable=yes
UninstallLogMode=append
VersionInfoVersion={#AppFileVersion}

[Languages]
Name: "chinesesimp"; MessagesFile: "{#ProjectRoot}\installer\ChineseSimplified.isl"

[Files]
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Codex 额度哨兵"; Filename: "{app}\CodexQuotaGuard.exe"; WorkingDir: "{app}"
Name: "{group}\卸载 Codex 额度哨兵"; Filename: "{uninstallexe}"

[Run]
Filename: "{app}\CodexQuotaGuard.exe"; Description: "启动 Codex 额度哨兵"; Flags: nowait postinstall skipifsilent

[Code]
function OpenEvent(Access: Cardinal; Inherit: Boolean; Name: String): THandle;
 external 'contact@example.com stdcall';
function SetEvent(Handle: THandle): Boolean;
 external 'contact@example.com stdcall';
function CloseHandle(Handle: THandle): Boolean;
 external 'contact@example.com stdcall';
procedure StopGuard();
var Signal: THandle; I: Integer;
begin
 Signal := OpenEvent(2, False, 'Local\CodexQuotaGuardExit');
 if Signal <> 0 then begin SetEvent(Signal); CloseHandle(Signal); end;
 for I := 1 to 50 do begin
  if not CheckForMutexes('Local\CodexQuotaGuard') then exit;
  Sleep(100);
 end;
end;
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
 StopGuard();
 if CheckForMutexes('Local\CodexQuotaGuard') then
  Result := '请在托盘退出 Codex 额度哨兵，再重试安装。'
 else Result := '';
end;
function InitializeUninstall(): Boolean;
begin
 StopGuard();Result := not CheckForMutexes('Local\CodexQuotaGuard');
 if not Result then MsgBox('请在托盘退出 Codex 额度哨兵，再重试卸载。',mbInformation,MB_OK);
end;
procedure CurStepChanged(CurStep: TSetupStep);
var Existing: String;
begin
 if CurStep = ssPostInstall then begin
  if RegQueryStringValue(HKCU,'Software\Microsoft\Windows\CurrentVersion\Run','CodexQuotaGuard',Existing) then
   RegWriteStringValue(HKCU,'Software\Microsoft\Windows\CurrentVersion\Run','CodexQuotaGuard','"'+ExpandConstant('{app}\CodexQuotaGuard.exe')+'"');
 end;
end;
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var Existing: String;
begin
 if CurUninstallStep = usPostUninstall then begin
  if RegQueryStringValue(HKCU,'Software\Microsoft\Windows\CurrentVersion\Run','CodexQuotaGuard',Existing) then
   if Existing = '"'+ExpandConstant('{app}\CodexQuotaGuard.exe')+'"' then
    RegDeleteValue(HKCU,'Software\Microsoft\Windows\CurrentVersion\Run','CodexQuotaGuard');
 end;
end;
