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
AppVersion=1.1.0
AppVerName={#Product} 1.1.0
DefaultDirName=D:\Program Files\{#Product}
DisableDirPage=yes
UsePreviousAppDir=yes
DefaultGroupName={#Product}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=admin
OutputDir=..\..\..\outputs
OutputBaseFilename={#Binary}-Setup-1.1.0-x64
SetupIconFile=N.ico
UninstallDisplayIcon={app}\{#Binary}.exe
WizardStyle=modern
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=no
RestartApplications=no
AppMutex=Local\LinkNat_Preview_01,Local\LinkNat_Test_01
[Languages]
Name: "zh"; MessagesFile: "..\..\ChineseSimplified.isl"
[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
[Files]
Source: "..\..\{#Binary}-publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs; Excludes: "Data\*,*.pdb"
[Icons]
Name: "{group}\{#Product}"; Filename: "{app}\{#Binary}.exe"
Name: "{autodesktop}\{#Product}"; Filename: "{app}\{#Binary}.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\{#Binary}.exe"; Description: "{cm:LaunchProgram,{#Product}}"; Flags: nowait postinstall skipifsilent runascurrentuser
[Code]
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
