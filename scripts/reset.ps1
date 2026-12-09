<#
.SYNOPSIS
  Hard reset: removes everything DexPanel put on this PC, rebuilds from scratch, installs again
  and checks that the agent is reachable.

.DESCRIPTION
  Run from an elevated PowerShell in the repository root:
      .\scripts\reset.ps1
  Add -SetNetworkPrivate to switch the current network(s) from Public to Private (needed for
  the firewall rule; only do this on your home network).

  Afterwards the pairing code AND the certificate are new, so on the iPhone:
    - remove the old "DexPanel Local CA" profile and the old web data, then
    - install + trust the new certificate and pair again (steps are printed at the end).
#>
param(
    [string]$InstallDir = (Join-Path $env:ProgramFiles 'DexPanel'),
    [switch]$SetNetworkPrivate
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$dataDir = Join-Path $env:ProgramData 'DexPanel'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated (Administrator) PowerShell.'
}

function Step($text) { Write-Host "`n== $text" -ForegroundColor Cyan }

# -- 1. Stop everything --
Step 'Stopping DexPanel'
$svc = Get-Service -Name 'DexPanel' -ErrorAction SilentlyContinue
if ($svc) {
    # A clean stop (not a kill) does not trigger the restart-on-failure actions.
    sc.exe config DexPanel start= demand | Out-Null
    Stop-Service -Name 'DexPanel' -Force -ErrorAction SilentlyContinue
}
# Leftovers from manual runs, and the companion (it keeps its files open).
Get-Process -Name 'DexPanel.Agent', 'DexPanel.Companion' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 2
if ($svc) {
    sc.exe delete DexPanel | Out-Null
    for ($i = 0; $i -lt 20 -and (Get-Service -Name 'DexPanel' -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 500 }
    Write-Host 'Service removed.'
}

# -- 2. Remove program, data, firewall rule, build output --
Step 'Removing files'
& (Join-Path $PSScriptRoot 'firewall-rule.ps1') -Remove
if (Test-Path $InstallDir) { Remove-Item -Recurse -Force $InstallDir; Write-Host "Removed $InstallDir" }

if (Test-Path $dataDir) {
    takeown /F $dataDir /R /A | Out-Null
    icacls $dataDir /reset /T /C /Q | Out-Null
    Get-ChildItem $dataDir -Recurse -Force -File | ForEach-Object { $_.Attributes = 'Normal' }
    Remove-Item -Recurse -Force $dataDir
    Write-Host "Removed $dataDir (old pairing code and certificates)"
}

# Old build output (only in the source folder: a release package's build can't be rebuilt).
if (Test-Path (Join-Path $root 'agent')) {
    foreach ($dir in @((Join-Path $root 'publish'), (Join-Path $root 'dashboard\dist'))) {
        if (Test-Path $dir) { Remove-Item -Recurse -Force $dir; Write-Host "Removed $dir" }
    }
}

# -- 3. Network profile --
Step 'Network'
$public = @(Get-NetConnectionProfile | Where-Object NetworkCategory -eq 'Public')
if ($public.Count -gt 0 -and $SetNetworkPrivate) {
    $public | ForEach-Object { Set-NetConnectionProfile -InterfaceIndex $_.InterfaceIndex -NetworkCategory Private; Write-Host "Set '$($_.Name)' to Private." }
} elseif ($public.Count -gt 0) {
    Write-Warning ("Network '" + ($public.Name -join "', '") + "' is Public: the iPhone will NOT be able to connect. " +
        "On your home network run again with -SetNetworkPrivate, or change it in Settings > Network & Internet.")
} else {
    Write-Host 'OK: no Public network.'
}

# -- 4. Fresh build + install --
Step 'Building and installing (takes a minute)'
& (Join-Path $PSScriptRoot 'install.ps1') -InstallDir $InstallDir

# -- 5. Checks --
Step 'Checks'
$exe = Join-Path $InstallDir 'DexPanel.Agent.exe'
$pairing = & $exe --show-pairing
$link = ($pairing | Select-String 'Pairing link:\s+(https://\S+)').Matches.Groups[1].Value
$ip = ([uri]$link).Host
$ok = $true

$s = Get-Service -Name 'DexPanel'
Write-Host ("Service:           " + $s.Status + " (" + $s.StartType + ")")
if ($s.Status -ne 'Running') { $ok = $false }

foreach ($url in @("http://${ip}:8420/api/health", "https://${ip}:8443/api/health")) {
    $out = (curl.exe -s -k -m 5 $url 2>$null) -join ''
    $good = $out -like '*"status":"ok"*'
    if (-not $good) { $ok = $false }
    Write-Host ("{0,-50} {1}" -f $url, $(if ($good) { 'OK' } else { 'NO ANSWER' }))
}

$rule = Get-NetFirewallRule -DisplayName 'DexPanel Agent (LAN)' -ErrorAction SilentlyContinue
Write-Host ("Firewall rule:     " + $(if ($rule) { 'present (Private networks)' } else { 'MISSING' }))
Get-NetConnectionProfile | ForEach-Object { Write-Host ("Network:           {0} = {1}" -f $_.Name, $_.NetworkCategory) }
if (@(Get-NetConnectionProfile | Where-Object NetworkCategory -eq 'Public').Count -gt 0) { $ok = $false }

Write-Host ''
if ($ok) { Write-Host 'Everything on the PC looks good.' -ForegroundColor Green }
else { Write-Host 'Something above is not OK - send me this output.' -ForegroundColor Red }

Write-Host @"

On the iPhone (the certificate and the code are NEW):
  1. Settings > General > VPN & Device Management: delete the old 'DexPanel Local CA' profile.
  2. Settings > Apps > Safari > Advanced > Website Data: delete $ip.
     If DexPanel is on the home screen, remove that icon too.
  3. In Safari open  http://${ip}:8420/setup  and follow it (install profile, then
     Settings > General > About > Certificate Trust Settings > turn on DexPanel Local CA).
  4. Open  https://${ip}:8443  and enter the pairing code below
     (then Share > Add to Home Screen, if you want the app icon back).

"@
$pairing | ForEach-Object { Write-Host "  $_" }
