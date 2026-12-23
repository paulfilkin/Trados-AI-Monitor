[Setup]
; Basic Information
AppName=Trados AI Monitor
AppVersion=2.0.0
AppVerName=Trados AI Monitor 2.0.0
VersionInfoVersion=2.0.0.0
AppPublisher=multifarious
AppPublisherURL=https://multifarious.filkin.com/
AppId={{E5355187-3764-43F6-ACD8-39E3A00686A1}
; The application holds this while it runs, and App.xaml.cs has the same name. Setup and Uninstall ask the user to close it
AppMutex=TradosAIMonitor_Running
DefaultDirName={autopf}\TradosAIMonitor
DefaultGroupName=Trados AI Monitor
UninstallDisplayIcon={app}\TradosAIMonitor.exe
Compression=lzma2
SolidCompression=yes
OutputDir=..\Releases
OutputBaseFilename=TradosAIMonitorSetup-2.0.0
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
SetupIconFile=icon.ico
PrivilegesRequired=lowest

[Files]
; Include everything from the publish folder (self-contained)
Source: "bin\Release\net10.0-windows\win-x64\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
; Explicitly include the icon file
Source: "icon.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "multifarious.png"; DestDir: "{app}"; Flags: ignoreversion
Source: "TradosAIMonitor.png"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
; Start Menu shortcut
Name: "{group}\Trados AI Monitor"; Filename: "{app}\TradosAIMonitor.exe"; WorkingDir: "{app}"; IconFilename: "{app}\icon.ico"
; Desktop shortcut
Name: "{autodesktop}\Trados AI Monitor"; Filename: "{app}\TradosAIMonitor.exe"; WorkingDir: "{app}"; IconFilename: "{app}\icon.ico"; Tasks: desktopicon
; Windows Startup shortcut (optional)
; Name: "{userstartup}\Trados AI Monitor"; Filename: "{app}\TradosAIMonitor.exe"; Parameters: "--startup"; WorkingDir: "{app}"; IconFilename: "{app}\icon.ico"; Tasks: startupicon

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop icon"; GroupDescription: "Additional icons:"
; Name: "startupicon"; Description: "Run Trados AI Monitor at &Windows startup"; GroupDescription: "Additional options:"

[Run]
; Option to launch after install
Filename: "{app}\TradosAIMonitor.exe"; Description: "Launch Trados AI Monitor"; Flags: nowait postinstall skipifsilent
; After an update that the application started, start it again. App.xaml.cs has the same switch
Filename: "{app}\TradosAIMonitor.exe"; Flags: nowait; Check: IsUpdate

[UninstallDelete]
; An earlier version wrote its certificate here. The application deletes it, and this covers a clean-up that could not run
Type: files; Name: "{app}\rootCert.pfx"
; Setup only removes a folder that it made itself, so an earlier one would stay behind empty
Type: dirifempty; Name: "{app}"

[Code]
function IsUpdate: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:RELAUNCH|no}') = 'yes');
end;

// An update does not run the uninstaller, so it keeps everything and asks nothing
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Parameters: String;
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    // Clears a Windows proxy that the application left behind, which would cut the user off from the internet
    Exec(ExpandConstant('{app}\ProxyCleanup.exe'), '', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

    // Removes the certificate and asks about the data. UninstallCleanup.cs has the same switches
    Parameters := '--uninstall';
    if UninstallSilent then
      Parameters := Parameters + ' --silent';
    Exec(ExpandConstant('{app}\TradosAIMonitor.exe'), Parameters, '', SW_SHOWNORMAL, ewWaitUntilTerminated, ResultCode);
  end;
end;
