# Starts the spike server for this PC only. In the CS2 console, type: connect 127.0.0.1:27015
param(
    [string]$ServerDir = (Join-Path $HOME 'PeekLab-server'),
    [string]$Map = 'de_mirage',
    [int]$Port = 27015,
    [string]$ClientAddon   # Workshop ID of the HUD addon, if you have one
)
$ErrorActionPreference = 'Stop'
$exe = Join-Path $ServerDir 'game\bin\win64\cs2.exe'
if (-not (Test-Path $exe)) { throw "No server in $ServerDir. Run setup-spike-server.ps1 first." }
$serverArgs = @('-dedicated', '-console', '-condebug', '-ip', '127.0.0.1', '-port', $Port, '-maxplayers', '10',
    '+sv_lan', '1', '+game_type', '0', '+game_mode', '0', '+map', $Map, '+exec', 'peeklab_spike.cfg')
if ($ClientAddon) { $serverArgs += '+mm_client_extra_addons', $ClientAddon }
& $exe @serverArgs
