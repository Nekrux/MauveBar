#ifndef AppVersion
  #define AppVersion "0.5.0"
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

[Tasks]
Name: "autostart"; Description: "{cm:Startup}"; Flags: unchecked

[Files]
Source: "..\build\MauveBar\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\MauveBar"; Filename: "{app}\MauveBar.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\MauveBar.exe"; Parameters: "--enable-startup"; Tasks: autostart; Flags: waituntilterminated
Filename: "{app}\MauveBar.exe"; Description: "{cm:Launch}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\MauveBar.exe"; Parameters: "--remove-startup"; RunOnceId: "RemoveMauveBarStartup"; Flags: waituntilterminated
