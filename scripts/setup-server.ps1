<#
Creates a CS2 dedicated server for PeekLab, in its own folder.

  -LinkFrom <CS2 folder>  Reuse the big .vpk files of an installed game through hard links and copy the rest.
                          Needs about 1 GB, not a full download. The installed game is only read.
  (without it)            Download the server with SteamCMD. Needs about 70 GB.

  -ServerDir <folder>     Where to put the server. With -LinkFrom it must be on the drive of the game.
                          Normally PeekLab-server in your user folder, or on the drive of the game if that is another one.

The folder is remembered, so everything else finds it. Run this again after every CS2 update.
#>
param(
    [string]$ServerDir,
    [string]$LinkFrom
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'server-folder.ps1')
if ($LinkFrom) { $LinkFrom = (Resolve-Path $LinkFrom).Path.TrimEnd('\') }
if (-not $ServerDir) { $ServerDir = Get-ServerFolder $LinkFrom }
$ServerDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ServerDir).TrimEnd('\')
$csgo = Join-Path $ServerDir 'game\csgo'
$marker = Join-Path $ServerDir '.linked'

if ($ServerDir -like '*\steamapps\*') { throw 'Choose a folder outside Steam. The installed game must stay untouched.' }
if (Get-Process cs2 -ErrorAction SilentlyContinue) { throw 'Close CS2 (and any running server) first.' }

if ($LinkFrom) {
    if (-not (Test-Path (Join-Path $LinkFrom 'game\bin\win64\cs2.exe'))) { throw "No CS2 in $LinkFrom" }
    if ((Split-Path -Qualifier $LinkFrom) -ne (Split-Path -Qualifier $ServerDir)) { throw "The server must be on the same drive as CS2, because it shares files with it. Leave out -ServerDir, or choose a folder on $(Split-Path -Qualifier $LinkFrom)" }
    if ((Test-Path $ServerDir) -and -not (Test-Path $marker) -and (Get-ChildItem $ServerDir -Force)) { throw "$ServerDir exists and is not a linked server." }
    New-Item -ItemType Directory -Force $ServerDir | Out-Null
    Set-Content $marker "Hard links to $LinkFrom. Never run SteamCMD on this folder: it could change the installed game."

    Write-Host 'Copying the small files...'
    robocopy (Join-Path $LinkFrom 'game') (Join-Path $ServerDir 'game') /E /XF *.vpk backup_round*.txt *.dem /XD addons /MT:8 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed with code $LASTEXITCODE" }

    Write-Host 'Linking the .vpk files...'
    foreach ($vpk in Get-ChildItem (Join-Path $LinkFrom 'game') -Recurse -File -Filter *.vpk) {
        $target = $ServerDir + $vpk.FullName.Substring($LinkFrom.Length)
        New-Item -ItemType Directory -Force (Split-Path -Parent $target) | Out-Null
        if (Test-Path $target) { Remove-Item $target }
        New-Item -ItemType HardLink -Path $target -Target $vpk.FullName | Out-Null
    }
} else {
    if (Test-Path $marker) { throw 'This is a linked server. SteamCMD could change the installed game through the links.' }
    $free = (Get-PSDrive (Split-Path -Qualifier $ServerDir).TrimEnd(':')).Free / 1GB
    if ($free -lt 80 -and -not (Test-Path $csgo)) { throw "About 80 GB is needed, $([int]$free) GB is free." }
    $steam = Join-Path $root '.cache\steamcmd'
    $exe = Join-Path $steam 'steamcmd.exe'
    if (-not (Test-Path $exe)) {
        New-Item -ItemType Directory -Force $steam | Out-Null
        Invoke-WebRequest 'https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip' -OutFile "$steam\steamcmd.zip" -UseBasicParsing
        Expand-Archive "$steam\steamcmd.zip" $steam -Force
        $sig = Get-AuthenticodeSignature $exe
        if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notlike '*Valve*') { throw 'steamcmd.exe is not signed by Valve.' }
    }
    & $exe +force_install_dir $ServerDir +login anonymous +app_update 730 validate +quit
    if (-not (Test-Path $csgo)) { throw 'SteamCMD did not install the server.' }
}

& (Join-Path $PSScriptRoot 'get-packages.ps1')
foreach ($p in (Get-Content (Join-Path $root 'versions.json') -Raw | ConvertFrom-Json).packages) {
    Expand-Archive (Join-Path $root ".cache\$(Split-Path -Leaf $p.url)") $csgo -Force
}

# CS2 replaces gameinfo.gi in every update, so this runs each time.
$gi = Join-Path $csgo 'gameinfo.gi'
$text = [IO.File]::ReadAllText($gi)
if ($text -notmatch 'csgo/addons/metamod') {
    $patched = [regex]::Replace($text, '(?m)^(\s*)Game_LowViolence.*$', "`$0`n`$1Game`tcsgo/addons/metamod", 1)
    if ($patched -eq $text) { throw 'gameinfo.gi has a new format. Metamod was not added.' }
    [IO.File]::WriteAllText($gi, $patched)
}

Save-ServerFolder $ServerDir
& (Join-Path $PSScriptRoot 'deploy.ps1') -ServerDir $ServerDir
Write-Host "Server is ready in $ServerDir. Start it with scripts\start-server.ps1"
