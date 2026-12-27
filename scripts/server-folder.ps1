# Where the CS2 server of PeekLab is. Setup writes it down, so that everything else finds it. The panel reads the same file.
$serverNote = Join-Path $HOME 'PeekLab-data\server-folder.txt'

function Get-ServerFolder([string]$Game) {
    $folder = Join-Path $HOME 'PeekLab-server'
    if (Test-Path $serverNote) {
        $noted = "$(Get-Content $serverNote -Raw -Encoding UTF8)".Trim()
        if ($noted) { $folder = $noted }
    }
    # The server shares files with the game, which only works on the same drive.
    if ($Game -and (Split-Path -Qualifier $Game) -ne (Split-Path -Qualifier $folder)) {
        $drive = Split-Path -Qualifier $Game
        $folder = if ($drive -eq (Split-Path -Qualifier $HOME)) { Join-Path $HOME 'PeekLab-server' } else { "$drive\PeekLab-server" }
    }
    $folder
}

function Save-ServerFolder([string]$Folder) {
    New-Item -ItemType Directory -Force (Split-Path -Parent $serverNote) | Out-Null
    [IO.File]::WriteAllText($serverNote, $Folder)
}
