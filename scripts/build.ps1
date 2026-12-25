# Builds PeekLab and runs the unit tests.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'get-packages.ps1') -ApiOnly

$dotnet = Join-Path $HOME '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
foreach ($name in 'PeekLab.Core', 'PeekLab.Modes.Repeek', 'PeekLab.Modes.Hold', 'PeekLab.Modes.Clear') {
    & $dotnet build (Join-Path $root "src\$name") -c Release -v quiet --nologo
    if ($LASTEXITCODE) { throw "$name did not build" }
}
& $dotnet test (Join-Path $root 'tests\PeekLab.Tests') --nologo
if ($LASTEXITCODE) { throw 'Tests failed' }
