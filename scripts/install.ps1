<#
.SYNOPSIS
  Builds DexPanel and installs the agent as a Windows Service that starts at boot.

.DESCRIPTION
  Run from an elevated PowerShell in the repository root:
      .\scripts\install.ps1
  Or on another PC, from an unzipped release package (scripts\package.ps1): the same command,
  nothing is built there and no .NET SDK or Node.js is needed.
  Re-run it to update: it stops the service, replaces the files and starts it again.
  Configuration, pairing token and certificates in %ProgramData%\DexPanel are kept.

  What it does:
    1. builds the dashboard and publishes the agent (scripts\build-all.ps1)
    2. copies it to %ProgramFiles%\DexPanel
    3. locks %ProgramData%\DexPanel down to SYSTEM + Administrators (token, CA private key)
    4. registers the "DexPanel" Event Log source (warnings/errors only, no log files)
    5. creates the service: LocalSystem (needed for CPU sensors), delayed automatic start,
       restart on failure (also when the PC's LAN address changes; exit code 3)
    6. opens the firewall for Private networks / local subnet only
    7. starts the service and prints the setup and pairing links
    8. installs the DexPanel app (window for the panel and Stream Deck; music and volume; starts at sign-in)
#>
param(
    [string]$InstallDir = (Join-Path $env:ProgramFiles 'DexPanel'),
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$serviceName = 'DexPanel'
$dataDir = Join-Path $env:ProgramData 'DexPanel'
$exe = Join-Path $InstallDir 'DexPanel.Agent.exe'
$companionExe = Join-Path $InstallDir 'companion\DexPanel.Companion.exe'
$runKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
$startMenuFolder = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs'
$startMenuLink = Join-Path $startMenuFolder 'DexPanel.lnk'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated (Administrator) PowerShell.'
}

# -- 1. Build (not in a release package: it has no source, only the finished build) --
$publish = Join-Path $root 'publish'
if (-not (Test-Path (Join-Path $root 'agent'))) { $SkipBuild = $true }
if (-not $SkipBuild) {
    & (Join-Path $PSScriptRoot 'build-all.ps1') -Output $publish
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}
if (-not (Test-Path (Join-Path $publish 'DexPanel.Agent.exe'))) { throw "No build found in $publish. Run without -SkipBuild." }
if (-not (Test-Path (Join-Path $publish 'wwwroot\index.html'))) { throw 'The dashboard is missing from the build (wwwroot\index.html).' }

# A framework-dependent build needs the .NET runtimes on this PC (a self-contained one brings them).
if (-not (Test-Path (Join-Path $publish 'coreclr.dll'))) {
    $runtimes = @()
    if (Get-Command dotnet -ErrorAction SilentlyContinue) { $runtimes = @(& dotnet --list-runtimes) }
    $missing = @('Microsoft.AspNetCore.App', 'Microsoft.WindowsDesktop.App') |
        Where-Object { $name = $_; -not ($runtimes | Where-Object { $_ -match "^$([regex]::Escape($name)) 11\." }) }
    if ($missing) {
        throw ("This build needs the .NET 11 runtime(s): $($missing -join ', '). Install them with:`n" +
            "  winget install Microsoft.DotNet.AspNetCore.11; winget install Microsoft.DotNet.DesktopRuntime.11`n" +
            "or use a self-contained release package (scripts\package.ps1).")
    }
}

# -- 2. Stop an existing service and copy files --
# The companion first: it runs from the install folder too, and it would start the panel again.
Get-Process -Name 'DexPanel.Companion' -ErrorAction SilentlyContinue | Stop-Process -Force
$existing = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($existing -and $existing.Status -ne 'Stopped') {
    Write-Host 'Stopping the running service...'
    Stop-Service -Name $serviceName -Force
    (Get-Service $serviceName).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
}
Start-Sleep -Milliseconds 500
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
# /XD uninstall: the .exe installer's uninstaller lives there; /MIR must not remove it.
robocopy $publish $InstallDir /MIR /XD uninstall /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copying files failed (robocopy exit code $LASTEXITCODE)." }

# -- 3. Protect the data folder --
# Self-healing: files left by earlier manual runs may have another owner, odd ACLs or the
# read-only flag, which stops the service (LocalSystem) from writing its config. Normalise them.
New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
# takeown uses the take-ownership privilege, so it works even on files whose ACL lists neither
# SYSTEM nor Administrators (icacls /setowner does not). /A = owner Administrators; no /D prompt
# needed because the folders are listable.
takeown /F $dataDir /R /A | Out-Null
# Lock down the FOLDER only (no /T): SYSTEM + Administrators, inherited by everything inside.
# (Applying /inheritance:r with /T to existing files stripped their ACL to nothing - not even
# SYSTEM could read agent.json afterwards. That was the "access denied" after a re-install.)
icacls $dataDir /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' /C /Q | Out-Null  # SYSTEM, Administrators
if ($LASTEXITCODE -ne 0) { throw 'Setting permissions on the data folder failed.' }
# Everything inside: drop explicit/broken ACLs and inherit from the folder.
if (Get-ChildItem $dataDir -Force) {
    icacls (Join-Path $dataDir '*') /reset /T /C /Q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Resetting permissions inside the data folder failed.' }
}
Get-ChildItem $dataDir -Recurse -Force -File | ForEach-Object { $_.Attributes = 'Normal' }
Get-ChildItem $dataDir -Filter '*.tmp' -Recurse -Force | Remove-Item -Force -ErrorAction SilentlyContinue

# -- 4. Event Log source --
if (-not [System.Diagnostics.EventLog]::SourceExists('DexPanel')) {
    [System.Diagnostics.EventLog]::CreateEventSource('DexPanel', 'Application')
}

# -- 5. Service --
if (-not $existing) {
    sc.exe create $serviceName binPath= "`"$exe`"" start= delayed-auto obj= LocalSystem DisplayName= 'DexPanel Agent' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Creating the service failed.' }
}
sc.exe config $serviceName binPath= "`"$exe`"" start= delayed-auto | Out-Null
sc.exe description $serviceName 'Local hardware telemetry for the DexPanel iPhone dashboard (LAN only).' | Out-Null
# Restart after 5 s, 10 s, 30 s; reset the counter after a day. failureflag 1 = a non-zero exit
# code (e.g. 3 = LAN address changed) also counts as a failure and triggers the restart.
sc.exe failure $serviceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null
sc.exe failureflag $serviceName 1 | Out-Null

# Let signed-in users start and stop the panel from the tray (DexPanel Companion) without an
# admin prompt. Only start (RP), stop (WP) and status (LC, RC): NOT changing the configuration.
$sd = ((sc.exe sdshow $serviceName) -join '').Trim()
$userAce = '(A;;RPWPLCRC;;;IU)'
if ($sd.StartsWith('D:') -and -not $sd.Contains($userAce)) {
    sc.exe sdset $serviceName ($sd -replace '^D:', "D:$userAce") | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Warning 'Could not allow turning the panel on/off from the tray.' }
}

# -- 6. Firewall --
& (Join-Path $PSScriptRoot 'firewall-rule.ps1')

# -- 7. Start --
$startedAt = Get-Date
try {
    Start-Service -Name $serviceName -ErrorAction Stop
    (Get-Service $serviceName).WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
} catch {
    Write-Host "`nThe service did not start. Reason (Event Log):" -ForegroundColor Red
    Start-Sleep -Seconds 2
    $events = Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $startedAt.AddSeconds(-5) } -ErrorAction SilentlyContinue |
        Where-Object { $_.ProviderName -in 'DexPanel', '.NET Runtime', 'Application Error' } | Select-Object -First 5
    if ($events) { $events | Format-List TimeCreated, ProviderName, Message } else { Write-Host '  (no event recorded)' }
    Write-Host "Port check:" -ForegroundColor Red
    netstat -ano | Select-String ':8420 |:8443 '
    Write-Host "Data folder permissions:" -ForegroundColor Red
    icacls $dataDir /T
    Get-ChildItem $dataDir -Force | Format-Table Name, Attributes, Length
    throw 'DexPanel service failed to start - send the output above.'
}
Start-Sleep -Seconds 2

# -- 8. Companion: music and volume (runs in each signed-in user's session) --
if (Test-Path $companionExe) {
    Set-ItemProperty -Path $runKey -Name 'DexPanel Companion' -Value "`"$companionExe`" --background"   # at every sign-in, without the window
    Remove-Item (Join-Path $startMenuFolder 'DexPanel Companion.lnk') -ErrorAction SilentlyContinue   # older name
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($startMenuLink)
    $link.TargetPath = $companionExe
    $link.Description = 'DexPanel: panel on/off, phone pairing and Stream Deck buttons'
    $link.Save()
    # Start it now as the signed-in user (explorer starts it without admin rights); opens the window.
    Start-Process explorer.exe -ArgumentList "`"$companionExe`""
    Write-Host 'DexPanel app started (Start menu: DexPanel); it starts in the background at every sign-in.'
} else {
    Write-Warning 'DexPanel Companion was not found in the build: the Media page will say the helper is not running.'
}

if (-not (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\PawnIO' -ErrorAction SilentlyContinue)) {
    Write-Warning 'PawnIO is not installed: CPU temperature, clocks and power will show "Needs PawnIO". Install with: winget install --id namazso.PawnIO -e'
}

Write-Host "`nDexPanel is installed and running as a service." -ForegroundColor Green
& $exe --show-pairing
Write-Host @"

  First time on this iPhone: open the setup link above in Safari and follow the steps
  (install + trust the certificate), then open the pairing link.
  Show the links again any time with:  & '$exe' --show-pairing   (elevated)
"@
