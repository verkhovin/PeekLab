# Builds the spikes and copies them, with the server settings, to an existing test server.
param([string]$ServerDir = (Join-Path $HOME 'PeekLab-server'))
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$csgo = Join-Path $ServerDir 'game\csgo'
if (-not (Test-Path $csgo)) { throw "No server in $ServerDir. Run setup-spike-server.ps1 first." }
$running = Get-Process cs2 -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$ServerDir\*" }
if ($running) { throw 'Close the test server window first. Your game can stay open.' }

& (Join-Path $PSScriptRoot 'build-spikes.ps1')
Copy-Item (Join-Path $root 'spikes\server\*.cfg') (Join-Path $csgo 'cfg') -Force
foreach ($name in 'BotSpike', 'HudSpike') {
    $to = Join-Path $csgo "addons\counterstrikesharp\plugins\PeekLab$name"
    New-Item -ItemType Directory -Force $to | Out-Null
    Copy-Item (Join-Path $root "spikes\$name\bin\Release\net10.0\PeekLab$name.*") $to -Force
}
Write-Host 'Spikes are up to date on the server.'
