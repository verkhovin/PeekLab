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
    # The exact versions from package-lock.json. Skipped when they are already there.
    $have = 'node_modules\.package-lock.json'
    if (-not (Test-Path $have) -or (Get-Item $have).LastWriteTime -lt (Get-Item 'package-lock.json').LastWriteTime) {
        npm ci --ignore-scripts --no-fund --no-audit
        if ($LASTEXITCODE) { throw 'npm could not install the packages of the web page' }
    }
    npm test --silent
    if ($LASTEXITCODE) { throw 'The tests of the web page failed' }
    npm run build --silent
    if ($LASTEXITCODE) { throw 'The web page did not build' }
} finally { Pop-Location }
