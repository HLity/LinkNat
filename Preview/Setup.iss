#ifdef Lite
#define Product "LinkNat Lite"
#define Binary "LinkNatLite"
#define Identity "HLity.LinkNatLite.1"
#define Config "networks.json"
#else
#define Product "LinkNat"
#define Binary "LinkNat"
#define Identity "HLity.LinkNatTrial"
#define Config "networks-v2.json"
#endif
[Setup]
AppId={#Identity}
AppName={#Product}
AppVersion=1.4.0
AppVerName={#Product} 1.4.0
DefaultDirName=D:\Program Files\{#Product}
DisableDirPage=yes
UsePreviousAppDir=yes
DefaultGroupName={#Product}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=admin
OutputDir=..\..\..\outputs
OutputBaseFilename={#Binary}-Setup-1.4.0-x64
SetupIconFile=N.ico
UninstallDisplayIcon={app}\{#Binary}.exe
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=no
RestartApplications=no
[Languages]
Name: "zh"; MessagesFile: "..\..\ChineseSimplified.isl"
[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
[Files]
Source: "ExitForSetup.ps1"; Flags: dontcopy
Source: "..\..\{#Binary}-fdd-publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs; Excludes: "Data\*,*.pdb"
[InstallDelete]
Type: files; Name: "{app}\hostfxr.dll"
Type: files; Name: "{app}\hostpolicy.dll"
Type: files; Name: "{app}\coreclr.dll"
[Icons]
Name: "{group}\{#Product}"; Filename: "{app}\{#Binary}.exe"
Name: "{autodesktop}\{#Product}"; Filename: "{app}\{#Binary}.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\{#Binary}.exe"; Description: "{cm:LaunchProgram,{#Product}}"; Flags: nowait postinstall skipifsilent runascurrentuser
[Code]
function InitializeSetup(): Boolean;
var
  Base: String;
  Entry: TFindRec;
  Status: Integer;
begin
  Result := False;
  if not RegQueryStringValue(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Base) then
    Base := ExpandConstant('{pf64}\dotnet');
  Base := AddBackslash(Base) + 'shared\Microsoft.WindowsDesktop.App\';
  if FindFirst(Base + '8.0.*', Entry) then begin
    try
      repeat
        if FileExists(Base + Entry.Name + '\PresentationFramework.dll') and (Pos('-', Entry.Name) = 0) then begin
          Result := True;
          exit;
        end;
      until not FindNext(Entry);
    finally
      FindClose(Entry);
    end;
  end;
  if MsgBox('需要 Microsoft .NET 8 桌面运行时 (x64)。是否打开微软官网下载？安装运行时后请重新运行安装程序。', mbConfirmation, MB_YESNO) = IDYES then
    ShellExec('open', 'https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0', '', '', SW_SHOWNORMAL, ewNoWait, Status);
end;
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Folder: String;
  Status: Integer;
begin
  Folder := ExpandConstant('{app}');
  if CompareText(Folder, 'D:\Program Files\{#Product}') <> 0 then begin
    Result := 'Please use D:\Program Files\{#Product}.';
    exit;
  end;
  if CheckForMutexes('Local\LinkNat_Preview_01,Local\LinkNat_Test_01') then begin
    Result := 'LinkNat 仍在运行，安装已暂停。';
    if WizardSilent then exit;
    if MsgBox('安装将断开当前网络并退出 LinkNat。旧版本将被结束，未保存的修改可能丢失。是否继续？', mbConfirmation, MB_OKCANCEL) <> IDOK then exit;
    ExtractTemporaryFile('ExitForSetup.ps1');
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
        '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\ExitForSetup.ps1') + '"',
        '', SW_HIDE, ewWaitUntilTerminated, Status) or (Status <> 0) then exit;
    if CheckForMutexes('Local\LinkNat_Preview_01,Local\LinkNat_Test_01') then exit;
    Result := '';
  end;
  if DirExists(Folder) then begin
    if not FileExists(Folder + '\{#Binary}.exe') and not FileExists(Folder + '\Data\networks.json') and not FileExists(Folder + '\Data\{#Config}') then begin
      Result := 'Installation directory already exists.';
      exit;
    end;
  end else if not ForceDirectories(Folder) then begin
    Result := 'Cannot create installation directory.';
    exit;
  end;
  if not Exec(ExpandConstant('{sys}\icacls.exe'), '"' + Folder + '" /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-32-545:(OI)(CI)RX"', '', SW_HIDE, ewWaitUntilTerminated, Status) or (Status <> 0) then
    Result := 'Cannot secure installation folder.';
end;
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usUninstall) and not UninstallSilent and FileExists(ExpandConstant('{app}\Data\{#Config}')) then
    if MsgBox('同时删除本版本已保存的网络和个人设置？', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then begin
      DeleteFile(ExpandConstant('{app}\Data\{#Config}'));
      DeleteFile(ExpandConstant('{app}\Data\{#Config}.tmp'));
      RemoveDir(ExpandConstant('{app}\Data'));
    end;
end;
