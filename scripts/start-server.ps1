# Starts the server for this PC only. In the CS2 console, type: connect 127.0.0.1:27015
param(
    [string]$ServerDir,
    [string]$Map = 'de_mirage',
    [int]$Port = 27015,
    [int]$SelfTest,        # Play this many reps without a person, then quit
    [ValidateSet('repeek', 'hold', 'clear')][string]$Mode = 'repeek',  # For the tests
    [switch]$CheckArenas,  # Check that every bot spot of a mode works, then quit
    [string]$ArenaFile,    # With -CheckArenas: check this arena set and not the built-in ones
    [switch]$CheckRejoin,  # Check that a player can leave, come back and practise again, then quit
    [switch]$CheckSwitch,  # Check that another mode can start during practice, and what happens when no bots join, then quit
    [int]$Seed             # Repeat a session with the seed from the log
)
$ErrorActionPreference = 'Stop'
if (-not $ServerDir) {
    # The setup writes down where it put the server.
    # Up to version 0.2.0 the data was in PeekLab-data. PeekLab moves it at its next start.
    $note = '.peeklab\data', 'PeekLab-data' | ForEach-Object { Join-Path $HOME "$_\server-folder.txt" } | Where-Object { Test-Path $_ } | Select-Object -First 1
    $ServerDir = if ($note) { (Get-Content $note -Raw -Encoding UTF8).Trim() } else { Join-Path $HOME '.peeklab\server' }
}
$exe = Join-Path $ServerDir 'game\bin\win64\cs2.exe'
if (-not (Test-Path $exe)) { throw "No server in $ServerDir. Run scripts\setup-server.ps1." }
$serverArgs = @('-dedicated', '-console', '-condebug', '-ip', '127.0.0.1', '-port', $Port, '-maxplayers', '64',
    '+sv_lan', '1', '+game_type', '0', '+game_mode', '0', '+map', $Map)
if ($Seed) { $serverArgs += '+peeklab_seed', $Seed }
if ($CheckArenas) { $serverArgs += '+peeklab_checkarenas', $Mode }
$env:PEEKLAB_CHECK_FILE = if ($ArenaFile) { (Resolve-Path $ArenaFile).Path }
if ($CheckRejoin) { $serverArgs += '+peeklab_checkrejoin', $Mode }
if ($CheckSwitch) { $serverArgs += '+peeklab_checkswitch' }
if ($SelfTest) { $serverArgs += '+peeklab_selftest', $SelfTest, $Mode }
& $exe @serverArgs
