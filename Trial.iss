[Setup]
AppId=HLity.LinkNatTrial
AppName=LinkNat
AppVersion=0.5.0
AppVerName=LinkNat 0.5.0
DefaultDirName=D:\Program Files\LinkNat
DefaultGroupName=LinkNat
DisableProgramGroupPage=yes
DisableDirPage=no
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=admin
OutputDir=..\..\outputs
OutputBaseFilename=LinkNat-Setup-0.5.0-x64
SetupIconFile=Desktop\N.ico
UninstallDisplayIcon={app}\LinkNat.exe
WizardStyle=modern
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=no
RestartApplications=no
AppMutex=Local\LinkNat_Test_01

[Languages]
Name: "zh"; MessagesFile: "..\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "D:\Program Files\PalWG\wg.exe"; DestDir: "{app}\Tools"; Flags: ignoreversion
Source: "D:\Program Files\PalWG\wireguard.exe"; DestDir: "{app}\Tools"; Flags: ignoreversion
Source: "..\package\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs; Excludes: "Data\*,*.key,*.conf,*.log,*.png,networks.json"

[Icons]
Name: "{group}\LinkNat"; Filename: "{app}\LinkNat.exe"
Name: "{autodesktop}\LinkNat"; Filename: "{app}\LinkNat.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\LinkNat.exe"; Description: "{cm:LaunchProgram,LinkNat}"; Flags: nowait postinstall skipifsilent runascurrentuser

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Folder: String;
  Status: Integer;
begin
  Folder := ExpandConstant('{app}');
  if (CompareText(ExtractFileDrive(Folder), 'D:') <> 0) or (CompareText(ExtractFileName(Folder), 'LinkNat') <> 0) then begin
    Result := 'Select a LinkNat folder on drive D:.';
    exit;
  end;
  if DirExists(Folder) then begin
    if not FileExists(Folder + '\LinkNat.exe') and not FileExists(Folder + '\Data\networks.json') then begin
      Result := 'Choose a new folder for LinkNat.';
      exit;
    end;
  end else if not ForceDirectories(Folder) then begin
    Result := 'Cannot create LinkNat folder.';
    exit;
  end;
  if not Exec(ExpandConstant('{sys}\icacls.exe'), '"' + Folder + '" /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-32-545:(OI)(CI)RX"', '', SW_HIDE, ewWaitUntilTerminated, Status) or (Status <> 0) then
    Result := 'Cannot secure LinkNat folder.';
end;
