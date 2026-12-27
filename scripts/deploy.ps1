# Puts PeekLab, with the server settings and arenas, on an existing server. In a source checkout it builds PeekLab first.
param([string]$ServerDir)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
if (-not $ServerDir) { $ServerDir = Get-ServerFolder }
$root = Split-Path -Parent $PSScriptRoot
$csgo = Join-Path $ServerDir 'game\csgo'
if (-not (Test-Path -LiteralPath $csgo)) { throw "There is no practice server in $ServerDir. Run Repair.cmd." }
$running = Get-Process cs2 -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$ServerDir\*" }
if ($running) { throw 'Stop the server first. Your game can stay open.' }

if (-not $isRelease) {
    $panel = Join-Path $root 'src\PeekLab.Panel\bin\Release\net10.0\PeekLab.Panel.dll'
    if (Test-Path $panel) {
        # Windows does not let us replace a program that is running.
        try { [IO.File]::Open($panel, 'Open', 'ReadWrite', 'None').Dispose() } catch { throw 'Close the PeekLab window first. Your game can stay open.' }
    }
    & (Join-Path $PSScriptRoot 'build.ps1')
    $serverFiles = Join-Path $root '.cache\server-files'
    & (Join-Path $PSScriptRoot 'stage.ps1') -To $serverFiles
}

# Our own arenas are replaced as a whole, so that deleted files do not stay behind.
$content = Join-Path $csgo 'addons\counterstrikesharp\plugins\PeekLab.Core\content'
if (Test-Path -LiteralPath $content) { Remove-Item -LiteralPath $content -Recurse -Force }
Get-ChildItem -LiteralPath $serverFiles | Copy-Item -Destination $csgo -Recurse -Force
# Without this line CS2 loads no plugins. Setup and every CS2 update put back the original file, so this runs each time.
$gi = Join-Path $csgo 'gameinfo.gi'
$text = [IO.File]::ReadAllText($gi)
if ($text -notmatch 'csgo/addons/metamod') {
    $patched = [regex]::Replace($text, '(?m)^(\s*)Game_LowViolence.*$', "`$0`n`$1Game`tcsgo/addons/metamod", 1)
    if ($patched -eq $text) { throw 'gameinfo.gi has a new format. Metamod was not added.' }
    [IO.File]::WriteAllText($gi, $patched)
}

Write-Host 'PeekLab is up to date on the server.'
