# Builds the spike plugins and runs the unit tests.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'get-packages.ps1') -ApiOnly

$dotnet = Join-Path $HOME '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
foreach ($name in 'BotSpike', 'HudSpike') {
    & $dotnet build (Join-Path $root "spikes\$name") -c Release -v quiet --nologo
    if ($LASTEXITCODE) { throw "$name did not build" }
}
& $dotnet test (Join-Path $root 'spikes\tests') --nologo
if ($LASTEXITCODE) { throw 'Tests failed' }
