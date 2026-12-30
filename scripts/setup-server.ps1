<#
Builds PeekLab and creates its CS2 server, in a folder of its own, or brings it up to date.

The server reuses the big .vpk files of your installed game through hard links and copies the rest. This needs about 1 GB.
The installed game is only read, and can stay open. The code for this is in src/PeekLab.Panel/Setup.

  -LinkFrom <CS2 folder>  Normally found through Steam.
  -ServerDir <folder>     Where to put the server. It must be on the drive of the game.
                          Normally .peeklab\server in your user folder, or .peeklab\server on the drive of the game if that is another one.
  -Download               Download a separate server with SteamCMD first. Needs about 70 GB.

The folder is remembered, so everything else finds it. The server needs this again after every CS2 update, and PeekLab does that by itself.
#>
param(
    [string]$ServerDir,
    [string]$LinkFrom,
    [switch]$Download
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $PSScriptRoot
if ($Download) {
    if (-not $ServerDir) { $ServerDir = Join-Path $HOME '.peeklab\server' }
    $ServerDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ServerDir).TrimEnd('\')
    $csgo = Join-Path $ServerDir 'game\csgo'
    if ($ServerDir -like '*\steamapps\*') { throw 'Choose a folder outside Steam. The installed game must stay untouched.' }
    if (Test-Path (Join-Path $ServerDir '.linked')) { throw 'This is a linked server. SteamCMD could change the installed game through the links.' }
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
& (Join-Path $PSScriptRoot 'deploy.ps1') -Setup -ServerDir $ServerDir -LinkFrom $LinkFrom
