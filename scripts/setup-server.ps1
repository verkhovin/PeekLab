<#
Creates a CS2 dedicated server for PeekLab, in its own folder.

It reuses the big .vpk files of your installed game through hard links and copies the rest. This needs about 1 GB.
The installed game is only read.

  -LinkFrom <CS2 folder>  Normally found through Steam.
  -ServerDir <folder>     Where to put the server. It must be on the drive of the game.
                          Normally PeekLab-server in your user folder, or on the drive of the game if that is another one.
  -Download               Download a separate server with SteamCMD instead. Needs about 70 GB.

The folder is remembered, so everything else finds it. The server needs this again after every CS2 update, and PeekLab.cmd does that by itself.
#>
param(
    [string]$ServerDir,
    [string]$LinkFrom,
    [switch]$Download
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'common.ps1')
if (-not $LinkFrom -and -not $Download) {
    $LinkFrom = Find-Game
    if (-not $LinkFrom) {
        Write-Host 'PeekLab did not find CS2 on this PC. In Steam, right-click CS2, then Manage, Browse local files.'
        $LinkFrom = (Read-Host 'Copy the address of that folder, paste it here and press Enter').Trim().Trim('"').TrimEnd('\')
        if (-not (Test-Game $LinkFrom)) { throw "CS2 is not in this folder: $LinkFrom" }
        Save-Note $gameNote $LinkFrom
    }
    Write-Host "Using CS2 in $LinkFrom"
}
if ($LinkFrom) {
    if (-not (Test-Game $LinkFrom)) { throw "CS2 is not in this folder: $LinkFrom" }
    $LinkFrom = (Resolve-Path -LiteralPath $LinkFrom).Path.TrimEnd('\')
}
if (-not $ServerDir) { $ServerDir = Get-ServerFolder $LinkFrom }
$ServerDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ServerDir).TrimEnd('\')
$csgo = Join-Path $ServerDir 'game\csgo'
$marker = Join-Path $ServerDir '.linked'
$stamp = Join-Path $ServerDir '.peeklab'

if ($ServerDir -like '*\steamapps\*') { throw 'Choose a folder outside Steam. The installed game must stay untouched.' }
if (Get-Process cs2 -ErrorAction SilentlyContinue) { throw 'Close CS2 first, then start PeekLab again.' }

if ($LinkFrom) {
    if ((Split-Path -Qualifier $LinkFrom) -ne (Split-Path -Qualifier $ServerDir)) { throw "The server must be on the same drive as CS2, because it shares files with it. Leave out -ServerDir, or choose a folder on $(Split-Path -Qualifier $LinkFrom)" }
    $drive = [IO.DriveInfo]::new((Split-Path -Qualifier $ServerDir))
    if ($drive.DriveFormat -notin 'NTFS', 'ReFS') { throw "CS2 is on a drive with the format $($drive.DriveFormat). PeekLab needs NTFS there, so that it can share the files of the game." }
    if (-not (Test-Path $csgo) -and $drive.AvailableFreeSpace -lt 2GB) { throw "Drive $($drive.Name) is almost full. PeekLab needs about 2 GB there while it sets up." }
    if ((Test-Path $ServerDir) -and -not (Test-Path $marker) -and (Get-ChildItem $ServerDir -Force)) { throw "$ServerDir exists and is not a linked server." }
    New-Item -ItemType Directory -Force $ServerDir | Out-Null
    Set-Content $marker "Hard links to $LinkFrom. Never run SteamCMD on this folder: it could change the installed game."

    if (Test-Path $stamp) { Remove-Item $stamp }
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
Write-Host 'Installing the plugins...'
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

Save-Note $serverNote $ServerDir
& (Join-Path $PSScriptRoot 'deploy.ps1') -ServerDir $ServerDir
if ($LinkFrom) { Save-Stamp $ServerDir $LinkFrom }
Write-Host "The practice server is ready in $ServerDir"
