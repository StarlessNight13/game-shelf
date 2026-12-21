#ifndef PayloadDir
  #error PayloadDir is required. Use scripts/Publish-Installer.ps1.
#endif
#ifndef AppVersion
  #error AppVersion is required.
#endif
#ifndef NumericVersion
  #error NumericVersion is required.
#endif

[Setup]
AppId={{9B6E77BA-244C-4564-A213-9F9B14965389}
AppName=Game Shelf
AppVersion={#AppVersion}
AppPublisher=Game Shelf contributors
AppPublisherURL=https://github.com/StarlessNight13/game-shelf
DefaultDirName={localappdata}\Programs\GameShelf
DefaultGroupName=Game Shelf
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
WizardStyle=modern
Compression=lzma2/normal
SolidCompression=yes
OutputDir=..\artifacts\packages
OutputBaseFilename=GameShelf-{#AppVersion}-win-x64-Setup
VersionInfoVersion={#NumericVersion}
VersionInfoTextVersion={#AppVersion}
; The updater reads this marker. Inno Setup truncates it beyond 60 characters.
VersionInfoDescription=Game Shelf Setup (Updater Restart Support) (Silent Update)
SetupIconFile=..\GameShelf-icon.ico
UninstallDisplayIcon={app}\GameShelf.App.exe
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Game Shelf"; Filename: "{app}\GameShelf.App.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\Game Shelf"; Filename: "{app}\GameShelf.App.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\GameShelf.App.exe"; Check: IsUpdaterRestart; Flags: nowait
Filename: "{app}\GameShelf.App.exe"; Description: "Launch Game Shelf"; Check: not IsUpdaterRestart; Flags: nowait postinstall skipifsilent unchecked

[Code]
function IsUpdaterRestart: Boolean;
begin
  Result := ExpandConstant('{param:RESTARTAPP|0}') = '1';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    { Remove only this installation's exact opt-in startup command. }
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'GameShelf', Command) then
      if CompareText(Command, '"' + ExpandConstant('{app}\GameShelf.App.exe') + '" --logon') = 0 then
        RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'GameShelf');
  end;
end;
