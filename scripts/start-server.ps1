# Starts the server for this PC only. In the CS2 console, type: connect 127.0.0.1:27015
param(
    [string]$ServerDir,
    [string]$Map = 'de_mirage',
    [int]$Port = 27015,
    [int]$SelfTest,        # Play this many reps without a person, then quit
    [ValidateSet('repeek', 'hold', 'clear')][string]$Mode = 'repeek',  # For the two tests
    [switch]$CheckArenas,  # Check that every bot spot of a mode works, then quit
    [int]$Seed             # Repeat a session with the seed from the log
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'server-folder.ps1')
if (-not $ServerDir) { $ServerDir = Get-ServerFolder }
$exe = Join-Path $ServerDir 'game\bin\win64\cs2.exe'
if (-not (Test-Path $exe)) { throw "No server in $ServerDir. Run setup-server.ps1 first." }
$serverArgs = @('-dedicated', '-console', '-condebug', '-ip', '127.0.0.1', '-port', $Port, '-maxplayers', '64',
    '+sv_lan', '1', '+game_type', '0', '+game_mode', '0', '+map', $Map)
if ($Seed) { $serverArgs += '+peeklab_seed', $Seed }
if ($CheckArenas) { $serverArgs += '+peeklab_checkarenas', $Mode }
if ($SelfTest) { $serverArgs += '+peeklab_selftest', $SelfTest, $Mode }
& $exe @serverArgs
