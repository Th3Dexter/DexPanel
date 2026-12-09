<#
.SYNOPSIS
  Allows the DexPanel ports through Windows Firewall on PRIVATE networks only, from the local subnet only.
  Run from an elevated PowerShell. Use -Remove to delete the rule.

.EXAMPLE
  .\scripts\firewall-rule.ps1                  # ports 8420 (setup) and 8443 (HTTPS dashboard)
  .\scripts\firewall-rule.ps1 -Ports 8420,8443
  .\scripts\firewall-rule.ps1 -Remove
#>
param(
    [int[]]$Ports = @(8420, 8443),
    [switch]$Remove
)
$ErrorActionPreference = 'Stop'
$name = 'DexPanel Agent (LAN)'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an elevated (Administrator) PowerShell.'
}

Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue | Remove-NetFirewallRule

if ($Remove) {
    Write-Host "Removed firewall rule '$name'."
    return
}

New-NetFirewallRule -DisplayName $name `
    -Direction Inbound -Action Allow -Protocol TCP -LocalPort $Ports `
    -Profile Private -RemoteAddress LocalSubnet | Out-Null

Write-Host "Inbound TCP $($Ports -join ', ') allowed on Private networks from LocalSubnet only."

$public = Get-NetConnectionProfile | Where-Object NetworkCategory -eq 'Public'
if ($public) {
    Write-Warning ("These networks are marked Public, so the rule does NOT apply to them: " +
        ($public.Name -join ', ') + ". If this is your home network, set it to Private in " +
        "Settings > Network & Internet > (your connection) > Network profile type.")
}
