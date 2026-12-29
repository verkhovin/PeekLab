<#
Runs this checkout apart from everything else, so that several versions can be tried at the same time.

It gets a CS2 server, data and ports of its own, all by name. The name is normally the folder of the checkout, so every worktree
has its own, and the same worktree gets the same ones again. Closing this window stops only this one.
#>
param(
    [string]$Name,       # Normally the name of the folder
    [switch]$NoBuild,    # Start what was built last time
    [switch]$SetupOnly,  # Prepare everything, but do not start
    [switch]$NoBrowser
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Name) { $Name = (Split-Path -Leaf $root).ToLower() }
if ($Name -notmatch '^[a-z0-9][a-z0-9-]*$') { throw "The name can only have small letters, digits and '-': $Name" }
$server = Join-Path $HOME "PeekLab-server-$Name"
$data = Join-Path $HOME "PeekLab-data-$Name"
$note = Join-Path $data 'ports.json'
New-Item -ItemType Directory -Force $data | Out-Null

function Get-UsedPort {
    $net = [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties()
    @($net.GetActiveUdpListeners()) + @($net.GetActiveTcpListeners()) | ForEach-Object Port
}
if (-not (Test-Path $note)) {
    # Also not the ports of the others that are not running now. 27015 and 27420 belong to the normal PeekLab.
    $others = @(Get-ChildItem (Join-Path $HOME 'PeekLab-data-*\ports.json') | ForEach-Object { Get-Content $_ -Raw | ConvertFrom-Json })
    $taken = @(Get-UsedPort) + @($others.game) + @($others.page)
    $game = 27040..27099 | Where-Object { $_ -notin $taken } | Select-Object -First 1
    $page = 27440..27499 | Where-Object { $_ -notin $taken } | Select-Object -First 1
    if (-not $game -or -not $page) { throw 'No free port. Delete PeekLab-data and PeekLab-server folders of old tests.' }
    @{ game = $game; page = $page } | ConvertTo-Json | Set-Content $note -Encoding ASCII
}
$ports = Get-Content $note -Raw | ConvertFrom-Json
$busy = @($ports.game, $ports.page) | Where-Object { $_ -in @(Get-UsedPort) }
if ($busy) { throw "'$Name' is already running, or another program uses port $busy. Close it first, or choose another -Name." }

if (-not $NoBuild) { & (Join-Path $PSScriptRoot 'deploy.ps1') -Setup -ServerDir $server -DataDir $data }
Write-Host "`n  $Name`n  Page:    http://127.0.0.1:$($ports.page)`n  In CS2:  connect 127.0.0.1:$($ports.game)`n"
if ($SetupOnly) { return }
& (Join-Path $PSScriptRoot 'panel.ps1') --ServerDir $server --DataDir $data --Port $ports.page --GamePort $ports.game --OpenBrowser (-not $NoBrowser)
