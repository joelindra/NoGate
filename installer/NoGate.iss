#ifndef PayloadDir
  #error Run installer\build.ps1 to compile NoGate and supply its version.
#endif

[Setup]
AppId={{56064FB0-1C39-4C59-8B71-B1825041EF96}
AppName=NoGate
AppVersion={#AppVersion}
AppVerName=NoGate v{#AppVersion}
AppPublisher=NoGate contributors
AppPublisherURL=https://github.com/joelindra/NoGate
AppSupportURL=https://github.com/joelindra/NoGate/issues
AppUpdatesURL=https://github.com/joelindra/NoGate/releases
VersionInfoVersion={#AppVersion}.0
VersionInfoProductVersion={#AppVersion}.0
VersionInfoDescription=NoGate Setup
VersionInfoProductName=NoGate
PrivilegesRequired=lowest
MinVersion=10.0
DefaultDirName={localappdata}\Programs\NoGate
DisableDirPage=yes
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
UninstallDisplayIcon={app}\NoGate.exe
AppMutex=Local\NoGate.Desktop
SetupMutex=Local\NoGate.Setup
CloseApplications=no
RestartApplications=no
SetupIconFile=..\src\NoGate.ico
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
OutputDir=output
OutputBaseFilename=NoGate-Setup-v{#AppVersion}

[Messages]
SetupAppRunningError=NoGate is running. Right-click its tray icon and choose Quit NoGate. Then click OK to continue.%n%nYou can leave Codex open.
UninstallAppRunningError=Right-click the NoGate tray icon and choose Quit NoGate, then click OK. Your local accounts and Codex data will be kept.

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; Flags: unchecked

[Files]
Source: "{#PayloadDir}\NoGate.exe"; DestDir: "{app}"; Flags: replacesameversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\NoGate"; Filename: "{app}\NoGate.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\NoGate"; Filename: "{app}\NoGate.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\NoGate.exe"; Description: "Launch NoGate"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\NoGate.exe.previous"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  InstalledVersion, SetupVersion: Int64;
begin
  Result := '';
  if not StrToVersion('{#AppVersion}.0', SetupVersion) then
  begin
    Result := 'Invalid setup version.';
    exit;
  end;
  if GetPackedVersion(ExpandConstant('{app}\NoGate.exe'), InstalledVersion) then
    if ComparePackedVersion(InstalledVersion, SetupVersion) > 0 then
      Result := 'A newer version of NoGate is installed. Please use the latest installer.';
  if not IsDotNetInstalled(net48, 0) then
    Result := 'NoGate requires Microsoft .NET Framework 4.8 or later. Install it and run setup again.';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Startup: String;
  Key: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    Key := 'Software\Microsoft\Windows\CurrentVersion\Run';
    if RegQueryStringValue(HKCU, Key, 'NoGate', Startup) then
      if CompareText(RemoveQuotes(Startup), ExpandConstant('{app}\NoGate.exe')) = 0 then
        RegDeleteValue(HKCU, Key, 'NoGate');
  end;
end;
