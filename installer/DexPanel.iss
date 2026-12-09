; DexPanel installer (Inno Setup 6.3+). Built by scripts\package.ps1, which passes:
;   /DAppVersion=0.1.0 /DArch=win-x64|win-arm64 /DPackageDir=<package folder> /DOutputDir=<dist>
; It runs the same scripts\install.ps1 as the PowerShell route, so both install exactly the same.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef Arch
  #define Arch "win-x64"
#endif
#ifndef PackageDir
  #error Pass /DPackageDir=<package folder> (use scripts\package.ps1)
#endif
#ifndef OutputDir
  #define OutputDir AddBackslash(SourcePath) + "..\dist"
#endif

[Setup]
AppId={{8F3C6A52-1D4B-4E8A-9C77-3B5E2A9D0F41}
AppName=DexPanel
AppVersion={#AppVersion}
AppVerName=DexPanel {#AppVersion}
AppPublisher=DexPanel
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\DexPanel
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
PrivilegesRequired=admin
MinVersion=10.0.17763
#if Arch == "win-arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
OutputDir={#OutputDir}
OutputBaseFilename=DexPanel-Setup-{#AppVersion}-{#Arch}
SetupIconFile={#SourcePath}\..\agent\src\DexPanel.Companion\app.ico
UninstallDisplayIcon={app}\companion\DexPanel.Companion.exe
UninstallDisplayName=DexPanel
; install.ps1 mirrors the build into {app} and leaves this folder alone.
UninstallFilesDir={app}\uninstall
LicenseFile={#SourcePath}\..\LICENSE
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=no
SetupLogging=yes

[Messages]
FinishedLabel=DexPanel is installed and running.%n%nThe DexPanel app is open (Start menu: DexPanel): its Panel page shows the setup and pairing links for your iPhone.

[Files]
; The build and the scripts are unpacked to a temporary folder; install.ps1 copies the build into {app}.
Source: "{#PackageDir}\publish\*"; DestDir: "{tmp}\payload\publish"; Flags: recursesubdirs ignoreversion
Source: "{#PackageDir}\scripts\*"; DestDir: "{tmp}\payload\scripts"; Flags: ignoreversion
Source: "{#SourcePath}\setup-helper.ps1"; DestDir: "{tmp}\payload\scripts"; Flags: ignoreversion
; Kept for uninstalling.
Source: "{#PackageDir}\scripts\*"; DestDir: "{app}\uninstall\scripts"; Flags: ignoreversion
Source: "{#SourcePath}\setup-helper.ps1"; DestDir: "{app}\uninstall\scripts"; Flags: ignoreversion

[UninstallDelete]
; The program files were copied by install.ps1, not by this installer.
Type: filesandordirs; Name: "{app}"

[Run]
Filename: "https://pawnio.eu"; Description: "Open the PawnIO website (optional driver for CPU temperatures)"; Flags: postinstall shellexec runasoriginaluser unchecked skipifsilent; Check: not PawnIOInstalled

[Code]
function PawnIOInstalled: Boolean;
begin
  Result := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\PawnIO');
end;

function RunHelper(const Helper, Args, Log: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -ExecutionPolicy Bypass -File ' + AddQuotes(Helper) + ' -Log ' + AddQuotes(Log) +
    ' -InstallDir ' + AddQuotes(ExpandConstant('{app}')) + Args,
    '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Log: String;
  Code: Integer;
begin
  if CurStep <> ssPostInstall then Exit;
  Log := ExpandConstant('{%TEMP}\DexPanel-install.log');
  WizardForm.StatusLabel.Caption := 'Installing the DexPanel service...';
  WizardForm.ProgressGauge.Style := npbstMarquee;
  try
    if not RunHelper(ExpandConstant('{tmp}\payload\scripts\setup-helper.ps1'), '', Log) then
    begin
      MsgBox('DexPanel could not be installed. The details are in:' + #13#10 + Log, mbError, MB_OK);
      ShellExec('', 'notepad.exe', AddQuotes(Log), '', SW_SHOWNORMAL, ewNoWait, Code);
    end;
  finally
    WizardForm.ProgressGauge.Style := npbstNormal;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Args: String;
begin
  if CurUninstallStep <> usUninstall then Exit;
  Args := ' -Uninstall';
  if (not UninstallSilent) and (MsgBox('Also delete DexPanel''s settings, pairing code and certificates?' + #13#10 +
      'Keep them if you will install DexPanel again: the iPhone then keeps working without a new setup.',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
    Args := Args + ' -RemoveData';
  if not RunHelper(ExpandConstant('{app}\uninstall\scripts\setup-helper.ps1'), Args,
      ExpandConstant('{%TEMP}\DexPanel-uninstall.log')) then
    MsgBox('Part of the removal failed. The details are in %TEMP%\DexPanel-uninstall.log', mbError, MB_OK);
end;
