; «Диктовка AiMouse» — Inno Setup script.
; Build: pwsh -NoProfile -File tools/build-installer.ps1 [-Version 0.1.9] [-Exe <exe>]
; The single AiMouseDictation.exe stays the portable version; this setup makes a normal installation:
; Program Files (or "only for me", the user's choice), a folder in Start with shortcuts, an optional
; desktop shortcut, an optional Start-with-Windows entry, an uninstaller - and it closes a running copy
; before replacing the files.
#ifndef Version
  #define Version "0.0.0"
#endif
#ifndef NumericVersion
  #define NumericVersion Version
#endif
#ifndef Exe
  #define Exe "..\publish\AiMouseDictation.exe"
#endif
#define AppName "Диктовка AiMouse"
#define AppExe "AiMouseDictation.exe"
#define AppId "{8E0D5C2A-7B4F-4E6A-9C3D-1A2B3C4D5E6F}"
#define Repo "https://github.com/FamousMonsterr/jot-aimouse_csharp"

[Setup]
; The braces are doubled: AppId is the literal {8E0D5C2A-...}, and Setup adds _is1 for its Uninstall key.
AppId={{8E0D5C2A-7B4F-4E6A-9C3D-1A2B3C4D5E6F}
AppName={#AppName}
AppVersion={#Version}
AppPublisher=FamousMonsterr
AppPublisherURL={#Repo}
AppSupportURL={#Repo}/issues
AppUpdatesURL={#Repo}/releases
VersionInfoVersion={#NumericVersion}
VersionInfoCompany=FamousMonsterr
VersionInfoDescription=Установщик «Диктовки AiMouse»
VersionInfoProductName={#AppName}
; {autopf} is Program Files when installing for everyone, %LOCALAPPDATA%\Programs when only for this user.
DefaultDirName={autopf}\AiMouseDictation
DisableProgramGroupPage=yes
DefaultGroupName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputDir=..\publish\installer
OutputBaseFilename=AiMouseDictation-Setup-x64
SetupIconFile=..\src\AiMouseDictation.App\app.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern dark
; Program Files is the default; the dialog offers "only for me" (no administrator rights) as well.
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
; The program has no window Restart Manager could close: [Code] below asks it to exit properly.
CloseApplications=no
; The page before the wizard: the program carries VB-CABLE (VB-Audio Software, donationware), which its licence
; asks to name in the installer.
InfoBeforeFile=..\third_party\VBCABLE\NOTICE.txt
RestartApplications=no
UsePreviousTasks=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
russian.TaskAutostart=Запускать с Windows
russian.TaskAutostartGroup=Другие задачи:
russian.UninstallEntry=Удалить %1
russian.CloseRunning=Программа «Диктовка AiMouse» сейчас работает.%1Закройте её (значок в области уведомлений → «Выход») и нажмите «ОК».
russian.StillRunning=Не удалось закрыть работающую «Диктовку AiMouse». Закройте её и запустите снова.
russian.RemoveData=Удалить также настройки и историю диктовок?%1%1Они хранятся отдельно от программы и останутся, если установить её снова.
english.TaskAutostart=Start with Windows
english.TaskAutostartGroup=Other tasks:
english.UninstallEntry=Uninstall %1
english.CloseRunning=AiMouse Dictation is running.%1Close it (the icon in the notification area → «Выход») and press OK.
english.StillRunning=The running copy of AiMouse Dictation could not be closed. Close it and start again.
english.RemoveData=Also remove the settings and the dictation history?%1%1They are kept apart from the program and stay for a future installation.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "autostart"; Description: "{cm:TaskAutostart}"; GroupDescription: "{cm:TaskAutostartGroup}"

[Files]
Source: "{#Exe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\{cm:UninstallEntry,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

; The same value the program's own «Запускать с Windows» writes (HKCU Run, "AiMouseDictation").
[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "AiMouseDictation"; ValueData: """{app}\{#AppExe}"""; Tasks: autostart; Flags: uninsdeletevalue

; Runs after installation (a checkbox on the last page; always in a silent update started from the program).
; /START=0 skips it (tests).
[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:AutoStartProgram,{#AppName}}"; Flags: postinstall nowait runasoriginaluser; Check: StartRequested

[Code]
var
  RemoveUserData: Boolean;

function StartRequested(): Boolean;
begin
  Result := ExpandConstant('{param:START|1}') <> '0';
end;

// Processes called AiMouseDictation.exe that run from Folder (empty = anywhere). A process whose path
// cannot be read is ignored: it may belong to another account or run elevated, and it is never counted
// as ours, let alone ended. (The helper's --quit reaches every copy that listens, wherever it lives.)
function CountRunning(const Folder: String): Integer;
var
  Locator, Services, Processes: Variant;
  I: Integer;
  Path, Prefix: String;
begin
  Result := 0;
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Services := Locator.ConnectServer('.', 'root\CIMV2', '', '');
    Processes := Services.ExecQuery('SELECT ProcessId, ExecutablePath FROM Win32_Process WHERE Name="AiMouseDictation.exe"');
    Prefix := AddBackslash(Uppercase(Folder));
    for I := 0 to Processes.Count - 1 do
    begin
      Path := '';
      try
        Path := Processes.ItemIndex(I).ExecutablePath;      // Variant -> String
        Path := Uppercase(Path);
      except
        Path := '';
      end;
      if (Path <> '') and ((Folder = '') or (Pos(Prefix, Path) = 1)) then
        Result := Result + 1;
    end;
  except
    Result := 0;
  end;
end;

// Ends the copies running from {app} by force (only what Setup is about to replace).
procedure KillRunningInApp();
var
  Locator, Services, Processes: Variant;
  I, ResultCode: Integer;
  Path, Prefix: String;
begin
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Services := Locator.ConnectServer('.', 'root\CIMV2', '', '');
    Processes := Services.ExecQuery('SELECT ProcessId, ExecutablePath FROM Win32_Process WHERE Name="AiMouseDictation.exe"');
    Prefix := AddBackslash(Uppercase(ExpandConstant('{app}')));
    for I := 0 to Processes.Count - 1 do
    begin
      Path := '';
      try
        Path := Processes.ItemIndex(I).ExecutablePath;      // Variant -> String
        Path := Uppercase(Path);
      except
        Path := '';
      end;
      if (Path <> '') and (Pos(Prefix, Path) = 1) then
        Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /PID ' + IntToStr(Processes.ItemIndex(I).ProcessId), '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    end;
  except
  end;
  Sleep(1500);
end;

// Closes the running copy before Setup touches the files. Versions 0.1.9 and later exit on `--quit`
// and take their tray icon along; an older copy is closed by the user, or by force when Setup runs
// silently (an update started from inside the program). QuitHelper is an exe that understands --quit.
function CloseRunningCopy(const QuitHelper: String; var Error: String): Boolean;
var
  ResultCode: Integer;
begin
  Result := True;
  Error := '';
  if FileExists(QuitHelper) then
    Exec(QuitHelper, '--quit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  if CountRunning(ExpandConstant('{app}')) = 0 then
    Exit;
  if WizardSilent() or UninstallSilent() then
    KillRunningInApp()
  else
    MsgBox(FmtMessage(CustomMessage('CloseRunning'), [#13#10#13#10]), mbInformation, MB_OK);
  Result := CountRunning(ExpandConstant('{app}')) = 0;
  if not Result then
    Error := CustomMessage('StillRunning');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Error: String;
begin
  Result := '';
  ExtractTemporaryFile('AiMouseDictation.exe');
  if not CloseRunningCopy(ExpandConstant('{tmp}\AiMouseDictation.exe'), Error) then
    Result := Error;
end;

function InitializeUninstall(): Boolean;
var
  Error: String;
begin
  Result := CloseRunningCopy(ExpandConstant('{app}\AiMouseDictation.exe'), Error);
  if not Result then
  begin
    MsgBox(Error, mbError, MB_OK);
    Exit;
  end;
  RemoveUserData := False;
  if not UninstallSilent() then
    RemoveUserData := MsgBox(FmtMessage(CustomMessage('RemoveData'), [#13#10]), mbConfirmation, MB_YESNO) = IDYES;
end;

// Settings, history, sounds and downloaded updates live apart from the program (%LOCALAPPDATA%).
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usUninstall) and RemoveUserData then
    DelTree(ExpandConstant('{localappdata}\AiMouseDictation'), True, True, True);
end;
