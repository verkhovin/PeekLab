# Starts the control panel and opens it in the browser. Closing this window also stops the CS2 server.
param(
    [string]$ServerDir = (Join-Path $HOME 'PeekLab-server'),
    [switch]$NoBrowser
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$panel = Join-Path $root 'src\PeekLab.Panel\bin\Release\net10.0\PeekLab.Panel.dll'
$web = Join-Path $root 'web\dist'
if (-not (Test-Path $panel) -or -not (Test-Path (Join-Path $web 'index.html'))) { throw 'PeekLab is not built yet. Run scripts\deploy.ps1 first.' }

$dotnet = Join-Path $HOME '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
$Host.UI.RawUI.WindowTitle = 'PeekLab'
& $dotnet $panel --ServerDir $ServerDir --ContentDir (Join-Path $root 'content') --WebDir $web --OpenBrowser (-not $NoBrowser)
if ($LASTEXITCODE) { throw 'PeekLab stopped with an error.' }
