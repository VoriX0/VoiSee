; VoiSee installer script
; Build with Inno Setup 6 using scripts\build-installer.ps1

#define MyAppName "VoiSee"
#ifndef MyAppVersion
#define MyAppVersion "16.3.5"
#endif
#define MyAppPublisher "VoriX"
#define MyAppURL "https://github.com/VoriX0/VoiSe"
#define MyAppExeName "VoiSe.App.exe"

#ifndef PublishSource
#define PublishSource "..\artifacts\publish\VoiSe"
#endif

[Setup]
AppId={{A6F859F8-6D25-4A5F-A215-343D63B8B1C9}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={localappdata}\Programs\VoiSee
DefaultGroupName=VoiSee
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\artifacts\installer\{#MyAppVersion}
OutputBaseFilename=VoiSee-Setup-{#MyAppVersion}-x64
SetupIconFile=..\src\VoiSe.App\Assets\AppIcon.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
DirExistsWarning=no
UsePreviousAppDir=yes
DisableWelcomePage=no
DisableReadyPage=no

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
russian.DesktopShortcut=Создать ярлык на рабочем столе
english.DesktopShortcut=Create a desktop shortcut
russian.Shortcuts=Ярлыки:
english.Shortcuts=Additional shortcuts:
russian.BridgeGroup=Виртуальный микрофон:
english.BridgeGroup=Virtual microphone bridge:
russian.InstallCable=Установить VB-CABLE (оригинальный драйвер VB-Audio, donationware)
english.InstallCable=Install VB-CABLE (original VB-Audio driver, donationware)
russian.ConfigureMic=Автоматически настроить VoiSee Mic
english.ConfigureMic=Automatically configure VoiSee Mic
russian.StartingCable=Запуск установщика VB-CABLE…
english.StartingCable=Starting VB-CABLE installer...
russian.ConfiguringMic=Настройка VoiSee Mic…
english.ConfiguringMic=Configuring VoiSee Mic...
russian.LaunchApp=Запустить VoiSee
english.LaunchApp=Launch VoiSee

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopShortcut}"; GroupDescription: "{cm:Shortcuts}"
#ifdef VBCABLE_BUNDLED
Name: "installvbcable"; Description: "{cm:InstallCable}"; GroupDescription: "{cm:BridgeGroup}"
Name: "configurevoiseemic"; Description: "{cm:ConfigureMic}"; GroupDescription: "{cm:BridgeGroup}"
#endif

#include "obsolete-desktop-files.iss"

[Files]
Source: "{#PublishSource}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "settings.json,soundboard.json,voice-presets.json,data\*,sounds\*,presets\*,scenes\*,*.user,*.suo"

[Icons]
Name: "{autoprograms}\VoiSee"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\AppIcon.ico"
Name: "{autodesktop}\VoiSee"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\AppIcon.ico"; Tasks: desktopicon

[Run]
#ifdef VBCABLE_BUNDLED
Filename: "{app}\{#MyAppExeName}"; Parameters: "--install-vb-cable ""{code:GetVBCableInstaller}"""; WorkingDir: "{app}"; Description: "{cm:InstallCable}"; StatusMsg: "{cm:StartingCable}"; Flags: shellexec waituntilterminated; Verb: runas; Tasks: installvbcable; Check: ShouldInstallVBCable
Filename: "{app}\{#MyAppExeName}"; Parameters: "--configure-vb-cable"; WorkingDir: "{app}"; Description: "{cm:ConfigureMic}"; StatusMsg: "{cm:ConfiguringMic}"; Flags: shellexec waituntilterminated; Verb: runas; Tasks: configurevoiseemic; Check: ShouldConfigureVoiSeeMic
#endif
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent; Check: ShouldLaunchVoiSeePostInstall

[Registry]
#ifdef VBCABLE_BUNDLED
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\RunOnce"; ValueType: string; ValueName: "VoiSeeConfigureMic"; ValueData: """{app}\{#MyAppExeName}"" --resume-configure-vb-cable"; Tasks: configurevoiseemic; Check: ShouldScheduleVoiSeeMicAfterRestart; Flags: uninsdeletevalue
#endif

[UninstallRun]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--restore-vb-cable"; WorkingDir: "{app}"; Flags: shellexec waituntilterminated skipifdoesntexist; Verb: runas; RunOnceId: "RestoreVoiSeeVirtualMicNames"
Filename: "{cmd}"; Parameters: "/C reg.exe delete HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v VoiSee /f"; Flags: runhidden; RunOnceId: "RemoveVoiSeeAutostart"

[UninstallDelete]
; Keep user settings and sound library data in %LOCALAPPDATA%\VoiSe by default.
; The installer must not install developer/user categories, presets, scenes, or sounds.


[Code]
const
  RenderEndpointsKey = 'SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render';
  InterfaceNameValue = '{b3f8fa53-0004-438e-9003-51a46e139bfc},6';
  VBCableInterfaceName = 'VB-Audio Virtual Cable';
  DeviceStateNotPresent = 4;

var
  VBCableWasInstalled: Boolean;

function IsVBCableInstalled(): Boolean;
var
  Endpoints: TArrayOfString;
  I: Integer;
  Name: String;
  State: Cardinal;
begin
  Result := False;
  if not RegGetSubkeyNames(HKLM64, RenderEndpointsKey, Endpoints) then
    Exit;

  for I := 0 to GetArrayLength(Endpoints) - 1 do
  begin
    if RegQueryStringValue(HKLM64, RenderEndpointsKey + '\' + Endpoints[I] + '\Properties', InterfaceNameValue, Name)
      and (Name = VBCableInterfaceName)
      and RegQueryDWordValue(HKLM64, RenderEndpointsKey + '\' + Endpoints[I], 'DeviceState', State)
      and ((State and $F) <> DeviceStateNotPresent) then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

function InitializeSetup(): Boolean;
begin
  VBCableWasInstalled := IsVBCableInstalled();
  Result := True;
end;

function IsPreviousVoiSeeInstall(): Boolean;
var
  Dependencies: AnsiString;
begin
  { Only clean a recognized VoiSee folder. The exact file list never includes
    settings, user sounds, presets or scenes. [InstallDelete] runs before copy. }
  Result := FileExists(ExpandConstant('{app}\VoiSe.App.exe')) and
            FileExists(ExpandConstant('{app}\VoiSe.App.dll')) and
            FileExists(ExpandConstant('{app}\VoiSe.Audio.dll'));
  if Result then
    Result := LoadStringFromFile(ExpandConstant('{app}\VoiSe.App.deps.json'), Dependencies);
  if Result then
    Result := Pos('"VoiSe.App/', String(Dependencies)) > 0;
end;

function GetVBCableInstaller(Param: String): String;
var
  Candidate: String;
begin
  { Prefer the fully extracted VB-CABLE package. Running a copied setup EXE alone fails,
    because VB-CABLE setup expects its INF/CAT/SYS files next to the EXE. }
  Candidate := ExpandConstant('{app}\ThirdParty\VB-CABLE\_extracted\VBCABLE_Setup_x64.exe');
  if FileExists(Candidate) then
  begin
    Result := Candidate;
    exit;
  end;

  Candidate := ExpandConstant('{app}\ThirdParty\VB-CABLE\_extracted\VBCABLE_Setup.exe');
  if FileExists(Candidate) then
  begin
    Result := Candidate;
    exit;
  end;

  Candidate := ExpandConstant('{app}\ThirdParty\VB-CABLE\VBCABLE_Setup_x64.exe');
  if FileExists(Candidate) then
  begin
    Result := Candidate;
    exit;
  end;

  Candidate := ExpandConstant('{app}\ThirdParty\VB-CABLE\VBCABLE_Setup.exe');
  if FileExists(Candidate) then
  begin
    Result := Candidate;
    exit;
  end;

  Result := ExpandConstant('{app}\ThirdParty\VB-CABLE\_extracted\VBCABLE_Setup_x64.exe');
end;

function GetVBCableInstallerDir(Param: String): String;
begin
  Result := ExtractFileDir(GetVBCableInstaller(''));
end;

function VBCableInstallerExists(): Boolean;
begin
  Result := FileExists(GetVBCableInstaller(''));
end;

function ShouldInstallVBCable(): Boolean;
begin
  Result := (not VBCableWasInstalled) and VBCableInstallerExists();
end;

function ShouldConfigureVoiSeeMic(): Boolean;
begin
  Result := VBCableWasInstalled or WizardIsTaskSelected('installvbcable');
end;

function ShouldScheduleVoiSeeMicAfterRestart(): Boolean;
begin
  Result := (not VBCableWasInstalled) and WizardIsTaskSelected('installvbcable');
end;

function ShouldLaunchVoiSeePostInstall(): Boolean;
begin
#ifdef VBCABLE_BUNDLED
  { VB-CABLE usually requires a Windows restart before the CABLE devices become visible.
    Do not auto-launch VoiSee immediately after driver installation, otherwise the app
    will correctly report that the bridge is still missing. }
  Result := not ((not VBCableWasInstalled) and WizardIsTaskSelected('installvbcable'));
#else
  Result := True;
#endif
end;

function NeedRestart(): Boolean;
begin
#ifdef VBCABLE_BUNDLED
  Result := (not VBCableWasInstalled) and WizardIsTaskSelected('installvbcable');
#else
  Result := False;
#endif
end;
