# Builds PeekLab and runs the unit tests. The web page needs Node 22 or newer.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'get-packages.ps1') -ApiOnly

$dotnet = Join-Path $HOME '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
foreach ($name in 'PeekLab.Core', 'PeekLab.Modes.Repeek', 'PeekLab.Modes.Hold', 'PeekLab.Modes.Clear', 'PeekLab.Panel') {
    & $dotnet build (Join-Path $root "src\$name") -c Release -v quiet --nologo
    if ($LASTEXITCODE) { throw "$name did not build" }
}
& $dotnet test (Join-Path $root 'tests\PeekLab.Tests') --nologo
if ($LASTEXITCODE) { throw 'Tests failed' }

if (-not (Get-Command npm -ErrorAction SilentlyContinue)) { throw 'The web page needs Node. Install it from https://nodejs.org' }
Push-Location (Join-Path $root 'web')
try {
    node (Join-Path $PSScriptRoot 'web-packages.mjs')
    if ($LASTEXITCODE) { throw 'The packages of the web page are missing' }
    npm test --silent
    if ($LASTEXITCODE) { throw 'The tests of the web page failed' }
    npm run build --silent
    if ($LASTEXITCODE) { throw 'The web page did not build' }
} finally { Pop-Location }
