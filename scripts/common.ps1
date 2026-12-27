# Used by the other scripts: where the game and the PeekLab server are, and whether the server is up to date.
$dataFolder = Join-Path $HOME 'PeekLab-data'
# The panel reads the first one too.
$serverNote = Join-Path $dataFolder 'server-folder.txt'
$gameNote = Join-Path $dataFolder 'game-folder.txt'
# A release has the finished files in this folder. A source checkout builds them.
$serverFiles = Join-Path (Split-Path -Parent $PSScriptRoot) 'server-files'
$isRelease = Test-Path -LiteralPath $serverFiles

function Read-Note([string]$Note) {
    if (Test-Path -LiteralPath $Note) { "$(Get-Content -LiteralPath $Note -Raw -Encoding UTF8)".Trim() }
}

function Save-Note([string]$Note, [string]$Text) {
    New-Item -ItemType Directory -Force $dataFolder | Out-Null
    [IO.File]::WriteAllText($Note, $Text)
}

function Get-ServerFolder([string]$Game) {
    $folder = Read-Note $serverNote
    if (-not $folder) { $folder = Join-Path $HOME 'PeekLab-server' }
    # The server shares files with the game, which only works on the same drive.
    if ($Game -and (Split-Path -Qualifier $Game) -ne (Split-Path -Qualifier $folder)) {
        $drive = Split-Path -Qualifier $Game
        $folder = if ($drive -eq (Split-Path -Qualifier $HOME)) { Join-Path $HOME 'PeekLab-server' } else { "$drive\PeekLab-server" }
    }
    $folder
}

# [IO.File] and not Test-Path, because that one fails for a drive that is not there.
function Test-Game([string]$Folder) { $Folder -and [IO.File]::Exists("$Folder\game\bin\win64\cs2.exe") }

# The CS2 of the user, or nothing. Steam lists its libraries, which can be on several drives.
function Find-Game {
    $noted = Read-Note $gameNote
    if (Test-Game $noted) { return $noted }
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if (-not $steam) { $steam = (Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam' -ErrorAction SilentlyContinue).InstallPath }
    if (-not $steam) { return }
    $steam = $steam.Replace('/', '\').TrimEnd('\')
    $libraries = @($steam)
    $list = "$steam\steamapps\libraryfolders.vdf"
    if ([IO.File]::Exists($list)) {
        $libraries += [regex]::Matches([IO.File]::ReadAllText($list), '"path"\s+"([^"]+)"') | ForEach-Object { $_.Groups[1].Value.Replace('\\', '\').TrimEnd('\') }
    }
    foreach ($library in $libraries) {
        $app = "$library\steamapps\appmanifest_730.acf"
        if (-not [IO.File]::Exists($app)) { continue }
        $name = [regex]::Match([IO.File]::ReadAllText($app), '"installdir"\s+"([^"]+)"').Groups[1].Value
        $folder = "$library\steamapps\common\$name"
        if ($name -and (Test-Game $folder)) { return $folder }
    }
}

# Changes with every update of CS2.
function Get-GameBuild([string]$Game) {
    $app = Join-Path $Game '..\..\appmanifest_730.acf'
    $build = if (Test-Path -LiteralPath $app) { [regex]::Match([IO.File]::ReadAllText((Resolve-Path -LiteralPath $app)), '"buildid"\s+"(\d+)"').Groups[1].Value }
    $version = [regex]::Match([IO.File]::ReadAllText("$Game\game\csgo\steam.inf"), 'ClientVersion=(\d+)').Groups[1].Value
    "$version-$build"
}

function Get-PeekLabVersion {
    $file = Join-Path (Split-Path -Parent $PSScriptRoot) 'version.txt'
    if (Test-Path -LiteralPath $file) { (Get-Content -LiteralPath $file -Raw).Trim() } else { 'source' }
}

# What the server was set up for. Setup writes it as its last step, so a setup that was cut short is done again.
function Get-Stamp([string]$Game) { "PeekLab $(Get-PeekLabVersion)`nCS2 $(Get-GameBuild $Game)" }
function Save-Stamp([string]$ServerDir, [string]$Game) { [IO.File]::WriteAllText("$ServerDir\.peeklab", (Get-Stamp $Game)) }

# Why the server has to be set up before playing, or nothing when it is ready.
function Get-SetupReason([string]$ServerDir, [string]$Game) {
    if (-not [IO.File]::Exists("$ServerDir\game\bin\win64\cs2.exe")) { return 'PeekLab now sets up its practice server. This takes a few minutes, and is only needed once.' }
    # A server that was downloaded with SteamCMD is updated by hand. Without the game there is nothing to compare with.
    if (-not [IO.File]::Exists("$ServerDir\.linked") -or -not $Game) { return }
    $old = if ([IO.File]::Exists("$ServerDir\.peeklab")) { [IO.File]::ReadAllText("$ServerDir\.peeklab") } else { '' }
    $now = Get-Stamp $Game
    if ($old -eq $now) { return }
    if ($old -eq '') { return 'The practice server is not finished. PeekLab sets it up again.' }
    if (($old -split "`n")[1] -ne ($now -split "`n")[1]) { return 'CS2 was updated, so PeekLab updates its practice server.' }
    'This is another version of PeekLab, so it updates its practice server.'
}
