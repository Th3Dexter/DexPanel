<#
.SYNOPSIS
  Removes the DexPanel service, program files and firewall rules.
  Add -RemoveData to also delete %ProgramData%\DexPanel (configuration, pairing token, certificates).
#>
param(
    [string]$InstallDir = (Join-Path $env:ProgramFiles 'DexPanel'),
    [switch]$RemoveData,
    [switch]$KeepFiles   # the .exe uninstaller removes the program folder itself
)
$ErrorActionPreference = 'Stop'
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated (Administrator) PowerShell.'
}

# The app first: it would start the panel again.
Get-Process -Name 'DexPanel.Companion' -ErrorAction SilentlyContinue | Stop-Process -Force
$svc = Get-Service -Name 'DexPanel' -ErrorAction SilentlyContinue
if ($svc) {
    if ($svc.Status -ne 'Stopped') { Stop-Service -Name 'DexPanel' -Force; $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30)) }
    sc.exe delete DexPanel | Out-Null
    Write-Host 'Service removed.'
}

& (Join-Path $PSScriptRoot 'firewall-rule.ps1') -Remove

Get-Process -Name 'DexPanel.Companion' -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-ItemProperty -Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run' -Name 'DexPanel Companion' -ErrorAction SilentlyContinue
foreach ($name in 'DexPanel.lnk', 'DexPanel Companion.lnk') {
    Remove-Item (Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\$name") -ErrorAction SilentlyContinue
}
Start-Sleep -Milliseconds 500

if (-not $KeepFiles -and (Test-Path $InstallDir)) { Remove-Item -Recurse -Force $InstallDir; Write-Host "Removed $InstallDir." }

if ([System.Diagnostics.EventLog]::SourceExists('DexPanel')) { [System.Diagnostics.EventLog]::DeleteEventSource('DexPanel') }

$data = Join-Path $env:ProgramData 'DexPanel'
if ($RemoveData -and (Test-Path $data)) {
    Remove-Item -Recurse -Force $data
    Write-Host "Removed $data (token and certificates). Remove 'DexPanel Local CA' from the iPhone too:"
    Write-Host '  Settings -> General -> VPN & Device Management.'
} elseif (Test-Path $data) {
    Write-Host "Kept $data (configuration, token, certificates). Use -RemoveData to delete it."
}
