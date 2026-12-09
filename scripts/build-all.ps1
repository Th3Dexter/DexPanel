<#
.SYNOPSIS
  Builds the dashboard, then publishes the agent (with the dashboard embedded in wwwroot).

.EXAMPLE
  .\scripts\build-all.ps1
  .\scripts\build-all.ps1 -Output C:\DexPanel
  .\scripts\build-all.ps1 -SelfContained      # includes .NET: runs on PCs without it (see package.ps1)
#>
param(
    [string]$Output = (Join-Path (Resolve-Path (Join-Path $PSScriptRoot '..')) 'publish'),
    [string]$Configuration = 'Release',
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [switch]$SelfContained
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')

# Requirements, checked up front so a fresh PC gets a clear message instead of a build error.
if (-not (Get-Command npm -ErrorAction SilentlyContinue)) {
    throw 'Node.js is not installed. Install it with: winget install OpenJS.NodeJS.LTS (then open a new PowerShell).'
}
$nodeMajor = [int]((& node --version) -replace '^v(\d+).*', '$1')
if ($nodeMajor -lt 22) { throw "Node.js 22 or newer is needed (found $(& node --version)). Update: winget upgrade OpenJS.NodeJS.LTS" }
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -or -not (& dotnet --list-sdks | Select-String '^11\.')) {
    throw 'The .NET 11 SDK is not installed. Install it with: winget install Microsoft.DotNet.SDK.11 (then open a new PowerShell).'
}

Write-Host '== Dashboard: install, test, build ==' -ForegroundColor Cyan
Push-Location (Join-Path $root 'dashboard')
try {
    npm ci
    if ($LASTEXITCODE -ne 0) { throw 'npm ci failed' }
    npm test
    if ($LASTEXITCODE -ne 0) { throw 'Dashboard tests failed' }
    npm run build
    if ($LASTEXITCODE -ne 0) { throw 'Dashboard build failed' }
} finally { Pop-Location }

$sc = if ($SelfContained) { 'true' } else { 'false' }
Write-Host "== Agent: test, publish ($Runtime, self-contained: $sc) ==" -ForegroundColor Cyan
Push-Location (Join-Path $root 'agent')   # so agent\global.json selects the SDK
try {
    dotnet test --solution DexPanel.slnx -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw 'Agent tests failed' }
    if (Test-Path $Output) { Remove-Item -Recurse -Force $Output }
    dotnet publish src\DexPanel.Agent\DexPanel.Agent.csproj -c $Configuration -r $Runtime --self-contained $sc -o $Output
    if ($LASTEXITCODE -ne 0) { throw 'Agent publish failed' }
    # Companion (user-session helper for music and volume) goes into a subfolder.
    dotnet publish src\DexPanel.Companion\DexPanel.Companion.csproj -c $Configuration -r $Runtime --self-contained $sc -o (Join-Path $Output 'companion')
    if ($LASTEXITCODE -ne 0) { throw 'Companion publish failed' }
} finally { Pop-Location }

Write-Host "`nDone. Run: $Output\DexPanel.Agent.exe" -ForegroundColor Green
