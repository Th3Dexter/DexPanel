<#
.SYNOPSIS
  Builds a release package (zip) and the .exe installer to install DexPanel on other PCs.

.DESCRIPTION
  The package holds the finished build (self-contained: .NET is included), the scripts and the
  docs, but no source. On the other PC: unzip it, open an elevated PowerShell in that folder and run
      .\scripts\install.ps1
  No .NET SDK, Node.js or .NET runtime is needed there. Every PC gets its own pairing code and its
  own certificate (made on first start), so the phone pairs with each PC separately.

.EXAMPLE
  .\scripts\package.ps1
  .\scripts\package.ps1 -Runtime win-arm64
#>
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [string]$OutputDir = (Join-Path (Resolve-Path (Join-Path $PSScriptRoot '..')) 'dist')
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$stage = Join-Path ([IO.Path]::GetTempPath()) "DexPanel-package-$([guid]::NewGuid().ToString('N'))"

try {
    & (Join-Path $PSScriptRoot 'build-all.ps1') -Output (Join-Path $stage 'publish') -Runtime $Runtime -SelfContained
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

    New-Item -ItemType Directory -Force -Path (Join-Path $stage 'scripts') | Out-Null
    foreach ($s in 'install.ps1', 'uninstall.ps1', 'reset.ps1', 'firewall-rule.ps1') {
        Copy-Item (Join-Path $PSScriptRoot $s) (Join-Path $stage 'scripts')
    }
    Copy-Item (Join-Path $root 'docs') (Join-Path $stage 'docs') -Recurse
    foreach ($f in 'README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md') {
        $p = Join-Path $root $f
        if (Test-Path $p) { Copy-Item $p $stage }
    }

    $version = (Get-Item (Join-Path $stage 'publish\DexPanel.Agent.exe')).VersionInfo.ProductVersion -replace '\+.*$', ''
    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
    $zip = Join-Path $OutputDir "DexPanel-$version-$Runtime.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
    Write-Host "`nPackage: $zip" -ForegroundColor Green
    Write-Host 'On the other PC: unzip, open PowerShell as administrator in that folder, run .\scripts\install.ps1'

    # The .exe installer (Inno Setup: winget install JRSoftware.InnoSetup) from the same files.
    $iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
    if ($iscc) {
        & $iscc /Q "/DAppVersion=$version" "/DArch=$Runtime" "/DPackageDir=$stage" "/DOutputDir=$OutputDir" (Join-Path $root 'installer\DexPanel.iss')
        if ($LASTEXITCODE -ne 0) { throw 'Building the installer failed.' }
        Write-Host "Installer: $(Join-Path $OutputDir "DexPanel-Setup-$version-$Runtime.exe")" -ForegroundColor Green
    } else {
        Write-Warning 'Inno Setup 6 is not installed, so no .exe installer was built (winget install JRSoftware.InnoSetup).'
    }
} finally {
    if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
}
