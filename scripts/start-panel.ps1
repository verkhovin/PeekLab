# Starts the control panel of this checkout and opens it in the browser. Closing this window also stops the CS2 server.
param(
    [string]$ServerDir,
    [switch]$NoBrowser
)
$ErrorActionPreference = 'Stop'
try {
    $options = @('--OpenBrowser', (-not $NoBrowser))
    if ($ServerDir) { $options += '--ServerDir', $ServerDir }
    & (Join-Path $PSScriptRoot 'panel.ps1') @options
} catch {
    Write-Host "`n  $($_.Exception.Message)`n" -ForegroundColor Red
    exit 1
}
