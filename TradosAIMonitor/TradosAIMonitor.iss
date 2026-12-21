[Setup]
; Basic Information
AppName=Trados AI Monitor
AppVersion=1.3.2
AppVerName=Trados AI Monitor 1.3.2
VersionInfoVersion=1.3.2.0
AppPublisher=multifarious
AppPublisherURL=https://multifarious.filkin.com/
AppId={{E5355187-3764-43F6-ACD8-39E3A00686A1}
DefaultDirName={autopf}\TradosAIMonitor
DefaultGroupName=Trados AI Monitor
UninstallDisplayIcon={app}\TradosAIMonitor.exe
Compression=lzma2
SolidCompression=yes
OutputDir=..\Releases
OutputBaseFilename=TradosAIMonitorSetup-1.3.2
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
