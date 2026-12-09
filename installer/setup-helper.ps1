<#
.SYNOPSIS
  Used by the .exe installer (installer\DexPanel.iss): runs install.ps1 or uninstall.ps1 without a
  window and writes their output to a log, so a failure can be shown to the user.
#>
param(
    [Parameter(Mandatory)][string]$Log,
    [string]$InstallDir,
    [switch]$Uninstall,
    [switch]$RemoveData
)
$ErrorActionPreference = 'Stop'
$common = @{}
if ($InstallDir) { $common.InstallDir = $InstallDir }
try {
    if ($Uninstall) {
        & (Join-Path $PSScriptRoot 'uninstall.ps1') @common -KeepFiles -RemoveData:$RemoveData *>&1 | Out-File -FilePath $Log -Encoding utf8
    } else {
        & (Join-Path $PSScriptRoot 'install.ps1') @common -SkipBuild *>&1 | Out-File -FilePath $Log -Encoding utf8
    }
    exit 0
} catch {
    ($_ | Out-String) | Out-File -FilePath $Log -Append -Encoding utf8
    exit 1
}
