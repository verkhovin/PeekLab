# Starts the control panel and opens it in the browser. Closing this window also stops the CS2 server.
# Sets up the server first when that is needed: at the first start, and after an update of CS2 or PeekLab.
param(
    [string]$ServerDir,
    [switch]$NoBrowser,
    [switch]$Repair  # Set up the server again, also when it looks fine
)
$ErrorActionPreference = 'Stop'
try {
    . (Join-Path $PSScriptRoot 'common.ps1')
    $root = Split-Path -Parent $PSScriptRoot
    $version = Get-PeekLabVersion
    $Host.UI.RawUI.WindowTitle = if ($isRelease) { "PeekLab $version" } else { 'PeekLab' }

    $game = Find-Game
    $chosen = @{}
    if ($ServerDir) { $chosen.ServerDir = $ServerDir } else { $ServerDir = Get-ServerFolder $game }
    $reason = if ($Repair) { 'PeekLab sets up its practice server again. Your arenas and ratings stay.' } else { Get-SetupReason $ServerDir $game }
    if ($reason) {
        Write-Host "`n  $reason`n"
        & (Join-Path $PSScriptRoot 'setup-server.ps1') @chosen
        # The user may have shown us a game on another drive.
        if (-not $chosen.Count) { $ServerDir = Get-ServerFolder }
    }

    if ($isRelease) {
        $program = Join-Path $root 'app\PeekLab.exe'
        $first = @()
        $web = Join-Path $root 'app\web'
        $content = Join-Path $serverFiles 'addons\counterstrikesharp\plugins\PeekLab.Core\content'
        if (-not (Test-Path -LiteralPath $program)) { throw "app\PeekLab.exe is missing. Unpack the whole zip again. If the file disappears, your antivirus program may have removed it." }
    } else {
        $program = Join-Path $HOME '.dotnet\dotnet.exe'
        if (-not (Test-Path $program)) { $program = 'dotnet' }
        $first = @(Join-Path $root 'src\PeekLab.Panel\bin\Release\net10.0\PeekLab.Panel.dll')
        $web = Join-Path $root 'web\dist'
        $content = Join-Path $root 'content'
        if (-not (Test-Path $first[0]) -or -not (Test-Path (Join-Path $web 'index.html'))) { throw 'PeekLab is not built yet. Run scripts\deploy.ps1.' }
    }
    & $program @first --ServerDir $ServerDir --ContentDir $content --WebDir $web --OpenBrowser (-not $NoBrowser)
    if ($LASTEXITCODE) { throw 'PeekLab stopped with an error.' }
} catch {
    Write-Host "`n  $($_.Exception.Message)`n" -ForegroundColor Red
    exit 1
}
