# Makes the zip that players download, in dist. It has everything except CS2.
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$')][string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$to = Join-Path $root 'dist\PeekLab'
$zip = Join-Path $root "dist\PeekLab-$Version.zip"
& (Join-Path $PSScriptRoot 'build.ps1')
foreach ($old in $to, $zip) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }
New-Item -ItemType Directory -Force "$to\files\licences" | Out-Null

$dotnet = Join-Path $HOME '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = (Get-Command dotnet).Source }
$published = Join-Path $root 'dist\panel'
& $dotnet publish (Join-Path $root 'src\PeekLab.Panel') -c Release -r win-x64 --self-contained -o $published -v quiet --nologo `
    "-p:Version=$Version" -p:NoConsole=true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
if ($LASTEXITCODE) { throw 'The panel was not published' }
Copy-Item "$published\PeekLab.Panel.exe" "$to\PeekLab.exe"
Copy-Item (Join-Path $root 'web\dist') "$to\files\web" -Recurse
& (Join-Path $PSScriptRoot 'stage.ps1') -To "$to\files\server"
Copy-Item (Join-Path $root 'versions.json') "$to\files"

# The plugins of others, exactly as their authors published them.
& (Join-Path $PSScriptRoot 'get-packages.ps1')
$packages = (Get-Content (Join-Path $root 'versions.json') -Raw | ConvertFrom-Json).packages
New-Item -ItemType Directory -Force "$to\files\packages" | Out-Null
foreach ($p in $packages) { Copy-Item (Join-Path $root ".cache\$(Split-Path -Leaf $p.url)") "$to\files\packages" }

# The licences of PeekLab and of everything inside the zip.
Copy-Item (Join-Path $root 'LICENSE') "$to\files\licences\PeekLab.txt"
Copy-Item (Join-Path $root 'licences\*.txt') "$to\files\licences"
$sources = $packages | ForEach-Object { "$($_.name) $($_.version)`r`n  $($_.source)" }
Set-Content "$to\files\packages\Source code.txt" -Encoding Ascii -Value (@('PeekLab uses these programs of others, unchanged. Their licences are in the folder "licences". Their source code:', '') + $sources)
$sdk = Split-Path -Parent $dotnet
Copy-Item "$sdk\LICENSE.txt" "$to\files\licences\dotnet.txt"
Copy-Item "$sdk\ThirdPartyNotices.txt" "$to\files\licences\dotnet-third-party.txt"
foreach ($name in 'react', 'react-dom', 'scheduler', '@fontsource-variable/ibm-plex-sans') {
    Copy-Item (Join-Path $root "web\node_modules\$name\LICENSE") "$to\files\licences\$(Split-Path -Leaf $name).txt"
}
Set-Content "$to\Read me.txt" -Encoding Ascii @"
PeekLab $Version

1. Double-click PeekLab.exe. Keep it together with the folder "files".
2. PeekLab opens in your browser. The first start sets everything up and takes a few minutes.
3. To stop, choose Quit PeekLab in the menu at the top right of the page. It stops PeekLab and its practice server, but not your game.

PeekLab keeps running as an icon by the clock when you only close the page. After a few minutes without a player, it closes by itself.

New versions install themselves when you start PeekLab.

If something does not work, right-click the icon by the clock and choose Repair.

Help and news: https://github.com/verkhovin/PeekLab
PeekLab is free software under the AGPL-3.0. The source code of this version: https://github.com/verkhovin/PeekLab/tree/v$Version
"@

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($to, $zip, 'Optimal', $true)
Write-Host "Made $zip ($([Math]::Round((Get-Item $zip).Length / 1MB)) MB)"
