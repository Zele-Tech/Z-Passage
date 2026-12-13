#ifndef TargetArch
  #error TargetArch must be ARM64 or x64. Use BUILD.cmd.
#endif
#ifndef AppVersion
  #error AppVersion must be supplied by BUILD.cmd.
#endif
#if SameText(TargetArch, "ARM64")
  #define AllowedArch "arm64"
  #define Rid "win-arm64"
  #define ArchSuffix "ARM64"
#elif SameText(TargetArch, "x64")
  #define AllowedArch "x64compatible"
  #define Rid "win-x64"
  #define ArchSuffix "x64"
#else
  #error Unsupported target architecture
#endif
#define ProductName "Z-Passage"
#define AppExe "Z-Passage.exe"
#define Payload "..\build\manager-" + Rid
#define Notices "..\build\installer-notices-" + Rid
#define IconFile "..\manager\ZPassage\Assets\Z-Passage.ico"

[Setup]
AppId={{B6D43F9C-1D6E-4D52-9E07-32BFBD37F85E}
AppName={#ProductName}
AppVersion={#AppVersion}
AppPublisher=Zele-Tech
AppVerName={#ProductName} V{#AppVersion}
VersionInfoVersion={#AppVersion}
VersionInfoDescription=Z-Passage Setup ({#ArchSuffix})
VersionInfoCompany=Zele-Tech
DefaultDirName={autopf}\Zele-Tech\Z-Passage
DefaultGroupName=Z-Passage
UsePreviousAppDir=yes
UsePreviousTasks=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
MinVersion=10.0.17763
ArchitecturesAllowed={#AllowedArch}
ArchitecturesInstallIn64BitMode={#AllowedArch}
OutputDir=..\installer_output
OutputBaseFilename=Z-Passage-V{#AppVersion}-Setup-{#ArchSuffix}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupLogging=yes
CloseApplications=no
RestartApplications=no
SetupIconFile={#IconFile}
UninstallDisplayIcon={app}\Assets\Z-Passage.ico,0
UninstallDisplayName=Z-Passage
UninstallFilesDir={app}\Uninstall

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
#ifdef HasCroatian
Name: "croatian"; MessagesFile: "compiler:Languages\Croatian.isl"
#endif

[CustomMessages]
english.StartMenuTask=Create a Start menu shortcut
english.DesktopTask=Create a desktop shortcut
english.LaunchManager=Open Z-Passage
english.UninstallLayout=Please uninstall the previous Z-Passage development build in Windows Settings before installing this version. Your Z-Passage profiles and settings are retained.
english.CloseForMaintenance=Close Z-Passage and all HMI windows to continue? Active HMI monitoring will end. Unsaved settings edits will be discarded. Setup will first request a normal exit.
english.ForceForMaintenance=Some Z-Passage processes are still running. Force them to close?
english.CloseManually=Z-Passage is still running. Exit the manager using its notification area menu and close all HMI windows, then retry. No files have been replaced.
english.CloseCheckFailed=Unable to verify that Z-Passage is closed. Close all its windows and retry. See the setup log.
english.ObsoleteEngine=An obsolete Z-Passage engine file remains. See the setup log.
english.StartMenuFailed=The Z-Passage Start menu shortcut could not be verified. See the setup log.
english.SwitchArch=Another architecture of Z-Passage is installed. Uninstall it first, then install this edition. Your profiles and settings are retained.
english.RemoveUserData=Uninstall Z-Passage and delete this Windows user's local PLC profiles, saved passwords, settings and Google sign-in? Data on Google Drive and other computers will remain.
english.RemoveUserDataFailed=Some local Z-Passage data could not be removed. Close any program using it and retry uninstallation.
#ifdef HasCroatian
croatian.StartMenuTask=Stvori prečac u izborniku Start
croatian.DesktopTask=Stvori prečac na radnoj površini
croatian.LaunchManager=Otvori Z-Passage
croatian.UninstallLayout=Prije instalacije ove verzije deinstalirajte prethodno razvojno izdanje programa Z-Passage u postavkama Windowsa. Vaši Z-Passage profili i postavke ostaju sačuvani.
croatian.CloseForMaintenance=Zatvoriti Z-Passage i sve HMI prozore za nastavak? Aktivni HMI nadzor prestaje. Nespremljene izmjene postavki bit će odbačene. Instalacija će prvo zatražiti normalan izlaz.
croatian.RemoveUserData=Deinstalirati Z-Passage i obrisati lokalne PLC profile, spremljene lozinke, postavke i Google prijavu ovog korisnika Windowsa? Podaci na Google Driveu i drugim računalima ostaju.
croatian.RemoveUserDataFailed=Dio lokalnih podataka Z-Passagea nije moguće ukloniti. Zatvorite programe koji ih koriste i ponovite deinstalaciju.
croatian.ForceForMaintenance=Neki procesi Z-Passagea još rade. Prisilno ih zatvoriti?
croatian.CloseManually=Z-Passage još radi. Zatvorite upravitelj kroz izbornik područja obavijesti i sve HMI prozore, zatim pokušajte ponovno. Datoteke nisu zamijenjene.
croatian.CloseCheckFailed=Nije moguće provjeriti je li Z-Passage zatvoren. Zatvorite sve njegove prozore i pokušajte ponovno. Pogledajte log instalacije.
croatian.ObsoleteEngine=Preostala je zastarjela datoteka HMI enginea. Pogledajte log instalacije.
croatian.StartMenuFailed=Nije moguće potvrditi prečac Z-Passage u izborniku Start. Pogledajte log instalacije.
croatian.SwitchArch=Instalirana je druga arhitektura programa Z-Passage. Najprije je deinstalirajte, zatim instalirajte ovo izdanje. Profili i postavke ostaju sačuvani.
#endif

[Tasks]
Name: "startmenuicon"; Description: "{cm:StartMenuTask}"
Name: "desktopicon"; Description: "{cm:DesktopTask}"; Flags: unchecked

[InstallDelete]
; The engine is an installer-owned payload; all profiles, credentials and user settings are outside it.
; CheckInstallationIdle runs before this phase. Replace the entire old engine, not just the EXE.
Type: filesandordirs; Name: "{app}\engine"; Check: OwnInstalledPayload
Type: files; Name: "{app}\licenses\Z-Passage-V*-Source.zip"; Check: OwnInstalledPayload

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Notices}\*"; DestDir: "{app}\licenses"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{app}\Uninstall Z-Passage"; Filename: "{uninstallexe}"; IconFilename: "{app}\Assets\Z-Passage.ico"
Name: "{commonprograms}\Z-Passage"; Filename: "{app}\{#AppExe}"; Parameters: "--manager"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\Z-Passage.ico"; Tasks: startmenuicon
Name: "{autodesktop}\Z-Passage"; Filename: "{app}\{#AppExe}"; Parameters: "--manager"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\Z-Passage.ico"; Tasks: desktopicon

[UninstallDelete]
Type: files; Name: "{commonprograms}\Z-Passage.lnk"

[Registry]
Root: HKLM64; Subkey: "Software\Zele-Tech\Z-Passage\Installation"; ValueType: string; ValueName: "Architecture"; ValueData: "{#ArchSuffix}"; Flags: uninsdeletevalue uninsdeletekeyifempty

[Run]
Filename: "{app}\{#AppExe}"; Parameters: "--manager"; WorkingDir: "{app}"; Flags: nowait runasoriginaluser; Check: ShouldRestartManager
Filename: "{app}\{#AppExe}"; Parameters: "--manager"; WorkingDir: "{app}"; Description: "{cm:LaunchManager}"; Flags: nowait postinstall skipifsilent runasoriginaluser; Check: not ShouldRestartManager

[Code]
var
  InstallationGate: THandle;
  RestartManager: Boolean;

function ShouldRestartManager(): Boolean;
begin
  Result := RestartManager or (ExpandConstant('{param:ZPassageRestartManager|0}') = '1');
end;

function PlcCreateMutex(Attributes: Cardinal; InitialOwner: Integer; Name: String): THandle;
  external 'CreateMutexW@kernel32.dll stdcall';
function PlcReleaseMutex(Handle: THandle): Integer;
  external 'ReleaseMutex@kernel32.dll stdcall';
function PlcGetFileAttributes(Path: String): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';
// Scope shutdown to the actual installation directory, not every vncviewer.exe.
// Request graceful exit first. After explicit consent, stop only verified remaining processes.
// Retain Inno Restart Manager as an independent file-lock check.
function PlcTopWindow(hWnd: HWND): HWND;
  external 'GetTopWindow@user32.dll stdcall';
function PlcNextWindow(hWnd: HWND; uCmd: Cardinal): HWND;
  external 'GetWindow@user32.dll stdcall';
function PlcWindowProcessId(hWnd: HWND; var ProcessId: Cardinal): Cardinal;
  external 'GetWindowThreadProcessId@user32.dll stdcall';
function PlcPostMessage(hWnd: HWND; Msg: Cardinal; WParam: WPARAM; LParam: LPARAM): Integer;
  external 'PostMessageW@user32.dll stdcall';
function PlcOpenProcess(Access: Cardinal; InheritHandle: Integer; Pid: Cardinal): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function PlcQueryImage(Handle: THandle; Flags: Cardinal; Buffer: String; var Size: Cardinal): Integer;
  external 'QueryFullProcessImageNameW@kernel32.dll stdcall';
function PlcWaitProcess(Handle: THandle; Milliseconds: Cardinal): Cardinal;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function PlcTerminateProcess(Handle: THandle; ExitCode: Cardinal): Integer;
  external 'TerminateProcess@kernel32.dll stdcall';
function PlcCloseHandle(Handle: THandle): Integer;
  external 'CloseHandle@kernel32.dll stdcall';

function ProcessImagePath(Handle: THandle): String;
var
  Buffer: String;
  Size: Cardinal;
begin
  Result := '';
  Size := 32768;
  SetLength(Buffer, Size);
  if PlcQueryImage(Handle, 0, Buffer, Size) <> 0 then
    Result := Copy(Buffer, 1, Size);
end;

function IsInstalledImage(const ImagePath, AppDir: String): Boolean;
begin
  Result := (CompareText(ImagePath, AddBackslash(AppDir) + '{#AppExe}') = 0) or
    (CompareText(ImagePath, AddBackslash(AppDir) + 'engine\vncviewer.exe') = 0) or
    (CompareText(ImagePath, AddBackslash(AppDir) + 'engine\Z-Passage-HMI.exe') = 0);
end;

procedure StopVerifiedRemaining(Pids: TStringList; const AppDir: String);
var
  I: Integer;
  Pid: Cardinal;
  Handle: THandle;
  ImagePath: String;
begin
  for I := 0 to Pids.Count - 1 do
  begin
    Pid := StrToInt(Pids[I]);
    // PROCESS_TERMINATE | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE.
    // Verify the actual image on the SAME handle used to terminate, not just a PID/name.
    Handle := PlcOpenProcess($00101001, 0, Pid);
    if Handle = 0 then
      Log('Maintenance: cannot open remaining PID ' + IntToStr(Pid))
    else
    begin
      try
        if PlcWaitProcess(Handle, 0) = 258 then // WAIT_TIMEOUT: still running
        begin
          ImagePath := ProcessImagePath(Handle);
          if IsInstalledImage(ImagePath, AppDir) then
          begin
            Log('Maintenance: graceful exit timed out; stopping verified PID ' + IntToStr(Pid) + ' ' + ImagePath);
            if PlcTerminateProcess(Handle, 1) = 0 then
              Log('Maintenance: stop failed for PID ' + IntToStr(Pid))
            else if PlcWaitProcess(Handle, 2000) <> 0 then
              Log('Maintenance: waiting for PID ' + IntToStr(Pid) + ' to exit.');
          end
          else Log('Maintenance: skipped PID with unmatched or unavailable image path: ' + IntToStr(Pid));
        end;
      finally
        PlcCloseHandle(Handle);
      end;
    end;
  end;
end;


function InstalledProcesses(const AppDir: String; Strict: Boolean): TStringList;
var
  Locator, Services, Processes, Proc: Variant;
  I: Integer;
  Pid: Cardinal;
  ImagePath, ManagerPath, EnginePath: String;
  Handle: THandle;
begin
  Result := TStringList.Create;
  try
    ManagerPath := AddBackslash(AppDir) + '{#AppExe}';
    EnginePath := AddBackslash(AppDir) + 'engine\vncviewer.exe';
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Services := Locator.ConnectServer('.', 'root\CIMV2');
    Processes := Services.ExecQuery('SELECT ProcessId, ExecutablePath FROM Win32_Process WHERE Name = ''Z-Passage.exe'' OR Name = ''vncviewer.exe'' OR Name = ''Z-Passage-HMI.exe''');
    for I := 0 to Processes.Count - 1 do
    begin
      Proc := Processes.ItemIndex(I);
      if not VarIsNull(Proc.ExecutablePath) then
      begin
        ImagePath := Proc.ExecutablePath;
        if (CompareText(ImagePath, ManagerPath) = 0) or (CompareText(ImagePath, EnginePath) = 0) or IsInstalledImage(ImagePath, AppDir) then
        begin
          Pid := Proc.ProcessId;
          Result.Add(IntToStr(Pid));
        end;
      end
      else
      begin
        Pid := Proc.ProcessId;
        Handle := PlcOpenProcess($1000, 0, Pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if Handle <> 0 then
        begin
          try
            ImagePath := ProcessImagePath(Handle);
            if IsInstalledImage(ImagePath, AppDir) then Result.Add(IntToStr(Pid));
            if ImagePath = '' then
            begin
              if Strict then RaiseException('Unable to identify a potentially active Z-Passage process.');
              Log('Maintenance: image path unavailable for PID ' + IntToStr(Pid));
            end;
          finally
            PlcCloseHandle(Handle);
          end;
        end
        else
        begin
          if Strict then RaiseException('Unable to identify a potentially active Z-Passage process.');
          Log('Maintenance: cannot identify PID ' + IntToStr(Pid) + '; not targeting it.');
        end;
        // Inno Restart Manager still checks locked payload files independently.
      end;
    end;
  except
    Result.Free;
    RaiseException(GetExceptionMessage);
  end;
end;

procedure RequestMaintenanceClose(Pids: TStringList);
var
  Wnd, NextWnd: HWND;
  Pid, MsgId: Cardinal;
  Count: Integer;
begin
  MsgId := RegisterWindowMessage('ZeleTech.ZPassage.MaintenanceClose.v1');
  if MsgId = 0 then RaiseException('Unable to register maintenance close message.');
  Wnd := PlcTopWindow(0);
  Count := 0;
  while (Wnd <> 0) and (Count < 16384) do
  begin
    NextWnd := PlcNextWindow(Wnd, 2); // GW_HWNDNEXT
    Pid := 0;
    if (PlcWindowProcessId(Wnd, Pid) <> 0) and (Pids.IndexOf(IntToStr(Pid)) >= 0) then
    begin
      // Older releases may ignore this protocol; a verified fallback follows the grace period.
      if PlcPostMessage(Wnd, MsgId, 0, 0) = 0 then
        Log('Maintenance: could not post request to a window.');
    end;
    Wnd := NextWnd;
    Count := Count + 1;
  end;
end;

function CloseInstalledApplications: String;
var
  Pids: TStringList;
  I: Integer;
  AppDir: String;
begin
  Result := '';
  AppDir := ExpandConstant('{app}');
  if not FileExists(AddBackslash(AppDir) + '{#AppExe}') and
     not FileExists(AddBackslash(AppDir) + 'engine\vncviewer.exe') and
     not FileExists(AddBackslash(AppDir) + 'engine\Z-Passage-HMI.exe') then Exit;
  try
    Pids := InstalledProcesses(AppDir, False);
    try
      if Pids.Count = 0 then Exit;
      if SuppressibleMsgBox(CustomMessage('CloseForMaintenance'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) <> IDYES then
      begin
        Result := CustomMessage('CloseManually');
        Exit;
      end;
      RestartManager := True;
      Log('Maintenance: requesting shutdown of installed Z-Passage processes.');
      RequestMaintenanceClose(Pids);
    finally
      Pids.Free;
    end;
    for I := 1 to 16 do
    begin
      Sleep(500);
      Pids := InstalledProcesses(AppDir, False);
      try
        if Pids.Count = 0 then
        begin
          Log('Maintenance: installed Z-Passage processes have exited.');
          Exit;
        end;
      finally
        Pids.Free;
      end;
    end;
    Pids := InstalledProcesses(AppDir, False);
    try
      if Pids.Count = 0 then Exit;
      if SuppressibleMsgBox(CustomMessage('ForceForMaintenance'), mbConfirmation,
          MB_YESNO or MB_DEFBUTTON2, IDNO) <> IDYES then
      begin
        Result := CustomMessage('CloseManually');
        Exit;
      end;
      StopVerifiedRemaining(Pids, AppDir);
    finally
      Pids.Free;
    end;
    for I := 1 to 10 do
    begin
      Pids := InstalledProcesses(AppDir, False);
      try
        if Pids.Count = 0 then
        begin
          Log('Maintenance: installed Z-Passage processes have exited after fallback.');
          Exit;
        end;
      finally
        Pids.Free;
      end;
      Sleep(500);
    end;
    Result := CustomMessage('CloseManually');
  except
    Log('Maintenance process check failed: ' + GetExceptionMessage);
    Result := CustomMessage('CloseCheckFailed');
  end;
end;

// Match the installation registry entry as well as its manager binary. This
// prevents cleanup of unrelated files when a fresh custom directory is chosen.
function OwnInstalledPayload(): Boolean;
var
  InstalledLocation: String;
begin
  Result := False;
  if RegQueryStringValue(HKLM64,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{B6D43F9C-1D6E-4D52-9E07-32BFBD37F85E}_is1',
    'InstallLocation', InstalledLocation) then
    Result := (CompareText(AddBackslash(InstalledLocation), AddBackslash(ExpandConstant('{app}'))) = 0) and
      FileExists(ExpandConstant('{app}\{#AppExe}'));
end;

// Installation never requests exit or terminates existing HMI processes.
// Uninstall retains its separate, explicit maintenance consent path.
function CheckInstallationIdle(): String;
var
  Pids: TStringList;
begin
  Result := '';
  try
    Pids := InstalledProcesses(ExpandConstant('{app}'), True);
    try
      if Pids.Count <> 0 then Result := CustomMessage('CloseManually');
    finally
      Pids.Free;
    end;
  except
    Log('Installation idle check failed: ' + GetExceptionMessage);
    Result := CustomMessage('CloseCheckFailed');
  end;
end;

// The supported manager and HMI launch routes acquire this same global mutex.
// Keep it through payload replacement; never acquire by terminating a process.
procedure ReleaseInstallationGate();
begin
  if InstallationGate <> 0 then
  begin
    PlcReleaseMutex(InstallationGate);
    PlcCloseHandle(InstallationGate);
    InstallationGate := 0;
  end;
end;

function AcquireInstallationGate(): Boolean;
var
  WaitResult: Cardinal;
begin
  Result := False;
  if InstallationGate <> 0 then
  begin
    Result := True;
    Exit;
  end;
  InstallationGate := PlcCreateMutex(0, 0, 'Global\ZeleTech.ZPassage.Installation.v1');
  if InstallationGate = 0 then Exit;
  WaitResult := PlcWaitProcess(InstallationGate, 0);
  if (WaitResult = 0) or (WaitResult = 128) then
    Result := True
  else
  begin
    PlcCloseHandle(InstallationGate);
    InstallationGate := 0;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if not AcquireInstallationGate() then
  begin
    Result := CustomMessage('CloseCheckFailed');
    Exit;
  end;
  Result := CheckInstallationIdle;
  // Only an identified running installation can enter the interactive close flow.
  if (Result = CustomMessage('CloseManually')) and not WizardSilent then
  begin
    Result := CloseInstalledApplications;
    if Result = '' then Result := CheckInstallationIdle;
  end;
  if Result <> '' then ReleaseInstallationGate();
end;

procedure DeinitializeSetup();
begin
  ReleaseInstallationGate();
end;

function InitializeUninstall(): Boolean;
var
  Problem: String;
begin
  Result := False;
  if DirExists(ExpandConstant('{localappdata}\Zele-Tech\Z-Passage')) and
     (SuppressibleMsgBox(CustomMessage('RemoveUserData'), mbConfirmation,
      MB_YESNO or MB_DEFBUTTON2, IDYES) <> IDYES) then Exit;
  Problem := CloseInstalledApplications;
  Result := Problem = '';
  if not Result then SuppressibleMsgBox(Problem, mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Parent, DataDir, StartupLink, PlacementKey: String;
begin
  if CurUninstallStep <> usUninstall then Exit;
  Parent := ExpandConstant('{localappdata}\Zele-Tech');
  DataDir := Parent + '\Z-Passage';
  StartupLink := ExpandConstant('{userstartup}\Z-Passage - Startup.lnk');
  PlacementKey := 'Software\Zele-Tech\Z-Passage\Placement';
  if DirExists(DataDir) then
  begin
    // Refuse redirected parent folders. DelTree itself does not traverse reparse points.
    if ((PlcGetFileAttributes(Parent) and $400) <> 0) or
       not DelTree(DataDir, True, True, True) then
      RaiseException(CustomMessage('RemoveUserDataFailed'));
  end;
  if FileExists(StartupLink) and not DeleteFile(StartupLink) then
    RaiseException(CustomMessage('RemoveUserDataFailed'));
  if RegKeyExists(HKCU, PlacementKey) and not RegDeleteKeyIncludingSubkeys(HKCU, PlacementKey) then
    RaiseException(CustomMessage('RemoveUserDataFailed'));
end;

function InitializeSetup(): Boolean;
var
  PreviousArch, InstalledLocation, UninstallCommand: String;
  UninstallKey: String;
begin
  Result := True;
  // Inno cannot append to an existing uninstall log in a different directory.
  // Require a one-time uninstall for the development build with the old layout.
  UninstallKey := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{B6D43F9C-1D6E-4D52-9E07-32BFBD37F85E}_is1';
  if RegKeyExists(HKLM64, UninstallKey) then
  begin
    if not RegQueryStringValue(HKLM64, UninstallKey, 'InstallLocation', InstalledLocation) or
       not RegQueryStringValue(HKLM64, UninstallKey, 'UninstallString', UninstallCommand) or
       (CompareText(AddBackslash(ExtractFileDir(RemoveQuotes(UninstallCommand))),
         AddBackslash(InstalledLocation) + 'Uninstall\') <> 0) then
    begin
      SuppressibleMsgBox(CustomMessage('UninstallLayout'), mbError, MB_OK, IDOK);
      Result := False;
      Exit;
    end;
  end;
  if RegQueryStringValue(HKLM64, 'Software\Zele-Tech\Z-Passage\Installation', 'Architecture', PreviousArch) then
    if CompareText(PreviousArch, '{#ArchSuffix}') <> 0 then
    begin
      SuppressibleMsgBox(CustomMessage('SwitchArch'), mbError, MB_OK, IDOK);
      Result := False;
    end;
end;


procedure CurStepChanged(CurStep: TSetupStep);
var
  LinkPath, Problem: String;
begin
  if CurStep = ssInstall then
  begin
    if InstallationGate = 0 then RaiseException(CustomMessage('CloseCheckFailed'));
    Problem := CheckInstallationIdle;
    if Problem <> '' then RaiseException(Problem);
  end;
  if CurStep = ssPostInstall then
  begin
    try
    if FileExists(ExpandConstant('{app}\engine\vncviewer.exe')) then
    begin
      Log('WARNING: Obsolete engine executable could not be removed.');
      SuppressibleMsgBox(CustomMessage('ObsoleteEngine'), mbError, MB_OK, IDOK);
    end;
    LinkPath := ExpandConstant('{commonprograms}\Z-Passage.lnk');
    if not WizardIsTaskSelected('desktopicon') then
      if FileExists(ExpandConstant('{autodesktop}\Z-Passage.lnk')) then
        if not DeleteFile(ExpandConstant('{autodesktop}\Z-Passage.lnk')) then
          Log('WARNING: Could not remove deselected desktop shortcut.');
    if not WizardIsTaskSelected('startmenuicon') then
    begin
      if FileExists(LinkPath) then
        if not DeleteFile(LinkPath) then Log('WARNING: Could not remove deselected Start menu shortcut.');
      Exit;
    end;
    if not FileExists(LinkPath) then
    begin
      try
        CreateShellLink(LinkPath, 'Z-Passage', ExpandConstant('{app}\{#AppExe}'),
          '--manager', ExpandConstant('{app}'), ExpandConstant('{app}\Assets\Z-Passage.ico'), 0, SW_SHOWNORMAL);
      except
        Log('Start menu shortcut fallback failed: ' + GetExceptionMessage);
      end;
    end;
    if FileExists(LinkPath) then
      Log('Start menu shortcut verified: ' + LinkPath)
    else
    begin
      Log('WARNING: Start menu shortcut missing: ' + LinkPath);
      SuppressibleMsgBox(CustomMessage('StartMenuFailed'), mbError, MB_OK, IDOK);
    end;
    finally
      // The payload and shortcuts are complete; permit optional postinstall Run.
      ReleaseInstallationGate();
    end;
  end;
end;
