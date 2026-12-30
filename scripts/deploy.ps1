# Builds PeekLab and puts it, with the server settings and arenas, on the CS2 server.
param(
    [string]$ServerDir,
    [string]$DataDir,    # Where to note the folder of the server. Normally PeekLab-data
    [switch]$Setup,      # Also make the server from the installed game, or bring it up to date
    [string]$LinkFrom    # For -Setup: the CS2 folder. Normally found through Steam
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$panel = Join-Path $root 'src\PeekLab.Panel\bin\Release\net10.0\PeekLab.Panel.dll'
if (Test-Path $panel) {
    # Windows does not let us replace a program that is running.
    try { [IO.File]::Open($panel, 'Open', 'ReadWrite', 'None').Dispose() } catch { throw 'Close the PeekLab window first. Your game can stay open.' }
}
& (Join-Path $PSScriptRoot 'build.ps1')
& (Join-Path $PSScriptRoot 'stage.ps1') -To (Join-Path $root '.cache\server-files')
$options = @('--Only', $(if ($Setup) { 'Setup' } else { 'Deploy' }))
if ($ServerDir) { $options += '--ServerDir', $ServerDir }
if ($DataDir) { $options += '--DataDir', $DataDir }
if ($LinkFrom) { $options += '--GameDir', $LinkFrom }
& (Join-Path $PSScriptRoot 'panel.ps1') @options
