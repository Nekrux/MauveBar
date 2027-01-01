#ifndef AppVersion
  #define AppVersion "0.7.0"
#endif

[Setup]
AppId={{DB0D0B99-3B6C-4D14-98AA-F5F13681072D}
AppName=MauveBar
AppVersion={#AppVersion}
AppPublisher=MauveBar
AppPublisherURL=https://github.com/Nekrux/MauveBar
DefaultDirName={localappdata}\Programs\MauveBar
DefaultGroupName=MauveBar
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
AppMutex=Local\MauveBar_0_1
CloseApplications=no
RestartApplications=no
UninstallDisplayIcon={app}\MauveBar.exe
SetupIconFile=..\src\MauveBar\Assets\MauveBar.ico
OutputDir=..\dist
OutputBaseFilename=MauveBar-{#AppVersion}-win-x64-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"

[CustomMessages]
english.Startup=Start MauveBar when signing in (30-second delay)
italian.Startup=Avvia MauveBar all'accesso (ritardo di 30 secondi)
english.Launch=Launch MauveBar
italian.Launch=Avvia MauveBar
english.StartupFailed=Installation completed, but Windows refused to configure automatic startup. You can try again in MauveBar Settings.
italian.StartupFailed=Installazione completata, ma Windows non ha configurato l'avvio automatico. Puoi riprovare dalle Impostazioni di MauveBar.
english.RemoveStartupFailed=Windows refused to remove the MauveBar startup task. Check Task Scheduler for the MauveBar task for this user.
italian.RemoveStartupFailed=Windows non ha rimosso l'attivita di avvio di MauveBar. Controlla l'Utilita di pianificazione.

[Tasks]
Name: "autostart"; Description: "{cm:Startup}"; Flags: unchecked

[Files]
Source: "..\build\MauveBar\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\MauveBar"; Filename: "{app}\MauveBar.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\MauveBar.exe"; Description: "{cm:Launch}"; Flags: nowait postinstall skipifsilent

[Code]
procedure ConfigureStartup(const Enable: Boolean);
var
  ResultCode: Integer;
  Args, FailureMessage: String;
begin
  if Enable then begin
    Args := '--enable-startup';
    FailureMessage := CustomMessage('StartupFailed');
  end else begin
    Args := '--remove-startup';
    FailureMessage := CustomMessage('RemoveStartupFailed');
  end;
  if not FileExists(ExpandConstant('{app}\MauveBar.exe')) then begin
    Log('MauveBar executable missing during startup configuration.');
    SuppressibleMsgBox(FailureMessage, mbInformation, MB_OK, IDOK);
    exit;
  end;
  if not Exec(ExpandConstant('{app}\MauveBar.exe'), Args, ExpandConstant('{app}'),
              SW_HIDE, ewWaitUntilTerminated, ResultCode) then begin
    Log('MauveBar startup configuration could not run.');
    SuppressibleMsgBox(FailureMessage, mbInformation, MB_OK, IDOK);
  end else if ResultCode <> 0 then begin
    Log(Format('MauveBar startup configuration returned exit code %d.', [ResultCode]));
    SuppressibleMsgBox(FailureMessage, mbInformation, MB_OK, IDOK);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('autostart') then
    ConfigureStartup(True);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    ConfigureStartup(False);
end;
