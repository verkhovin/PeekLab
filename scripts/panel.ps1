# Runs the panel that build.ps1 and stage.ps1 made, with the files of this checkout. All options go to the panel.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$program = Join-Path $root 'src\PeekLab.Panel\bin\Release\net10.0\PeekLab.Panel.dll'
$files = Join-Path $root '.cache\server-files'
$web = Join-Path $root 'web\dist'
if (-not (Test-Path $program) -or -not (Test-Path "$web\index.html") -or -not (Test-Path $files)) { throw 'PeekLab is not built yet. Run scripts\deploy.ps1.' }
$dotnet = Join-Path $HOME '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
& $dotnet $program --FilesDir $files --PackagesFile (Join-Path $root 'versions.json') --PackagesDir (Join-Path $root '.cache') --ContentDir (Join-Path $root 'content') --WebDir $web @args
if ($LASTEXITCODE) { throw 'PeekLab stopped with an error. The reason is above.' }
