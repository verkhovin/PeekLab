# Makes the zip that players download, in dist. It has everything except CS2 and the plugins of others, which the first start downloads.
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$')][string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$to = Join-Path $root 'dist\PeekLab'
$zip = Join-Path $root "dist\PeekLab-$Version.zip"
& (Join-Path $PSScriptRoot 'build.ps1')
foreach ($old in $to, $zip) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }
New-Item -ItemType Directory -Force "$to\app", "$to\scripts", "$to\licences" | Out-Null

$dotnet = Join-Path $HOME '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = (Get-Command dotnet).Source }
$published = Join-Path $root 'dist\panel'
& $dotnet publish (Join-Path $root 'src\PeekLab.Panel') -c Release -r win-x64 --self-contained -o $published -v quiet --nologo `
    "-p:Version=$Version" -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
if ($LASTEXITCODE) { throw 'The panel was not published' }
Copy-Item "$published\PeekLab.Panel.exe" "$to\app\PeekLab.exe"
Copy-Item (Join-Path $root 'web\dist') "$to\app\web" -Recurse
& (Join-Path $PSScriptRoot 'stage.ps1') -To "$to\server-files"

foreach ($name in 'common', 'deploy', 'get-packages', 'setup-server', 'start-panel') { Copy-Item (Join-Path $PSScriptRoot "$name.ps1") "$to\scripts" }
Copy-Item (Join-Path $root 'PeekLab.cmd'), (Join-Path $root 'Repair.cmd'), (Join-Path $root 'versions.json') $to
Set-Content "$to\version.txt" $Version -Encoding Ascii

# The licences of PeekLab and of everything inside the zip.
Copy-Item (Join-Path $root 'LICENSE') "$to\licences\PeekLab.txt"
$sdk = Split-Path -Parent $dotnet
Copy-Item "$sdk\LICENSE.txt" "$to\licences\dotnet.txt"
Copy-Item "$sdk\ThirdPartyNotices.txt" "$to\licences\dotnet-third-party.txt"
foreach ($name in 'react', 'react-dom', 'scheduler', '@fontsource-variable/ibm-plex-sans') {
    Copy-Item (Join-Path $root "web\node_modules\$name\LICENSE") "$to\licences\$(Split-Path -Leaf $name).txt"
}
Set-Content "$to\Read me.txt" -Encoding Ascii @"
PeekLab $Version

1. Close CS2.
2. Double-click PeekLab.cmd. The first start sets everything up and takes a few minutes.
3. The control panel opens in your browser. Keep the black window open while you play.

If something does not work, double-click Repair.cmd.

Help and news: https://github.com/verkhovin/PeekLab
PeekLab is free software under the AGPL-3.0. The source code of this version: https://github.com/verkhovin/PeekLab/tree/v$Version
"@

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($to, $zip, 'Optimal', $true)
Write-Host "Made $zip ($([Math]::Round((Get-Item $zip).Length / 1MB)) MB)"
