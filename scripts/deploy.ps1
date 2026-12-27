# Builds PeekLab and copies it, with the server settings and arenas, to an existing server.
param([string]$ServerDir)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'server-folder.ps1')
if (-not $ServerDir) { $ServerDir = Get-ServerFolder }
$root = Split-Path -Parent $PSScriptRoot
$csgo = Join-Path $ServerDir 'game\csgo'
if (-not (Test-Path $csgo)) { throw "No server in $ServerDir. Run setup-server.ps1 first." }
$running = Get-Process cs2 -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$ServerDir\*" }
if ($running) { throw 'Stop the server first. Your game can stay open.' }
$panel = Join-Path $root 'src\PeekLab.Panel\bin\Release\net10.0\PeekLab.Panel.dll'
if (Test-Path $panel) {
    # Windows does not let us replace a program that is running.
    try { [IO.File]::Open($panel, 'Open', 'ReadWrite', 'None').Dispose() } catch { throw 'Close the PeekLab window first. Your game can stay open.' }
}

& (Join-Path $PSScriptRoot 'build.ps1')
Copy-Item (Join-Path $root 'server\*.cfg') (Join-Path $csgo 'cfg') -Force

$css = Join-Path $csgo 'addons\counterstrikesharp'
function Copy-Build([string]$project, [string]$to, [string[]]$files) {
    New-Item -ItemType Directory -Force $to | Out-Null
    foreach ($file in $files) { Copy-Item (Join-Path $root "src\$project\bin\Release\net10.0\$file.*") $to -Force }
}
Copy-Build 'PeekLab.Api' "$css\shared\PeekLab.Api" 'PeekLab.Api'
Copy-Build 'PeekLab.Core' "$css\plugins\PeekLab.Core" 'PeekLab.Core', 'PeekLab.Domain'
foreach ($mode in 'Repeek', 'Hold', 'Clear') {
    Copy-Build "PeekLab.Modes.$mode" "$css\plugins\PeekLab.Modes.$mode" "PeekLab.Modes.$mode"
}

# Our own arenas are replaced as a whole, so that deleted files do not stay behind.
$content = "$css\plugins\PeekLab.Core\content"
if (Test-Path $content) { Remove-Item $content -Recurse -Force }
Copy-Item (Join-Path $root 'content') $content -Recurse
Write-Host 'PeekLab is up to date on the server.'
