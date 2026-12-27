# Collects everything that PeekLab puts on the CS2 server in one folder. The folder looks like game\csgo of the server. Run build.ps1 first.
param([Parameter(Mandatory)][string]$To)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (Test-Path -LiteralPath $To) { Remove-Item -LiteralPath $To -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $To 'cfg') | Out-Null
Copy-Item (Join-Path $root 'server\*.cfg') (Join-Path $To 'cfg')

$css = Join-Path $To 'addons\counterstrikesharp'
function Copy-Build([string]$project, [string]$folder, [string[]]$files) {
    New-Item -ItemType Directory -Force $folder | Out-Null
    foreach ($file in $files) { Copy-Item (Join-Path $root "src\$project\bin\Release\net10.0\$file.*") $folder }
}
Copy-Build 'PeekLab.Api' "$css\shared\PeekLab.Api" 'PeekLab.Api'
Copy-Build 'PeekLab.Core' "$css\plugins\PeekLab.Core" 'PeekLab.Core', 'PeekLab.Domain'
foreach ($mode in 'Repeek', 'Hold', 'Clear') {
    Copy-Build "PeekLab.Modes.$mode" "$css\plugins\PeekLab.Modes.$mode" "PeekLab.Modes.$mode"
}
Copy-Item (Join-Path $root 'content') "$css\plugins\PeekLab.Core\content" -Recurse
