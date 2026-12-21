#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\dist\GlassDesk-Portable-win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

[Setup]
AppId={{8D79E6D4-472A-4D7A-9C3E-248B92E7F4A1}
AppName=GlassDesk
AppVersion={#AppVersion}
AppPublisher=GlassDesk
DefaultDirName={localappdata}\GlassDesk
DefaultGroupName=GlassDesk
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir={#OutputDir}
OutputBaseFilename=GlassDesk-Setup-{#AppVersion}-win-x64
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Tao bieu tuong ngoai Desktop"; GroupDescription: "Tuy chon them:"
Name: "autostart"; Description: "Tu khoi dong cung Windows"; GroupDescription: "Tuy chon them:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\GlassDesk"; Filename: "{app}\GlassDesk.App.exe"
Name: "{group}\Go cai dat GlassDesk"; Filename: "{uninstallexe}"
Name: "{autodesktop}\GlassDesk"; Filename: "{app}\GlassDesk.App.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "GlassDesk"; ValueData: """{app}\GlassDesk.App.exe"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\GlassDesk.App.exe"; Description: "Mo GlassDesk ngay bay gio"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "taskkill.exe"; Parameters: "/F /IM GlassDesk.App.exe"; Flags: runhidden; RunOnceId: "KillGlassDesk"
Filename: "{app}\GlassDesk.App.exe"; Parameters: "--restore-taskbar"; Flags: runhidden; RunOnceId: "RestoreTaskbar"
