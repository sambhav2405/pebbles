; Installs for the current user only, so no administrator password is needed.
#ifndef Version
  #define Version "0.0.0"
#endif
[Setup]
AppId={{6E0B4C1D-2B7A-4B0E-9C39-7F1B5A6D2E10}
AppName=Pebbles
AppVersion={#Version}
AppPublisher=Pebbles contributors
AppCopyright=Copyright (c) Pebbles contributors
LicenseFile=..\LICENSE
DefaultDirName={localappdata}\Programs\Pebbles
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=Pebbles-Setup
SetupIconFile=..\Assets\pebbles.ico
UninstallDisplayIcon={app}\Pebbles.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; AI apps may be running Pebbles in the background during an update
CloseApplications=force
RestartApplications=no
[Tasks]
Name: desktop; Description: "Put a shortcut on the desktop"
[Files]
Source: "..\dist\Pebbles\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
[Icons]
Name: "{userprograms}\Pebbles"; Filename: "{app}\Pebbles.exe"
Name: "{userdesktop}\Pebbles"; Filename: "{app}\Pebbles.exe"; Tasks: desktop
[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Pebbles"; Flags: uninsdeletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Google\Chrome\NativeMessagingHosts\com.pebbles.memory"; ValueType: none; Flags: uninsdeletekey dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Edge\NativeMessagingHosts\com.pebbles.memory"; ValueType: none; Flags: uninsdeletekey dontcreatekey
Root: HKCU; Subkey: "Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\com.pebbles.memory"; ValueType: none; Flags: uninsdeletekey dontcreatekey
[Code]
function Reopen: Boolean;
var I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do if CompareText(ParamStr(I), '/REOPEN') = 0 then Result := True;
end;
// AI apps and browsers keep Pebbles running in the background. Only the copy in this folder is ended.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var Code: Integer;
begin
  Exec('powershell.exe', '-NoProfile -Command "Get-Process Pebbles -ErrorAction SilentlyContinue | Where-Object { $_.Path -like ''' + ExpandConstant('{app}') + '\*'' } | Stop-Process -Force"', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := '';
end;
[Run]
Filename: "{app}\Pebbles.exe"; Description: "Open Pebbles"; Flags: nowait postinstall skipifsilent
; an update started inside Pebbles opens it again
Filename: "{app}\Pebbles.exe"; Flags: nowait; Check: Reopen
