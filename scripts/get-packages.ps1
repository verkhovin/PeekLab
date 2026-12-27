# Downloads the pinned packages to .cache, checks their hashes, and puts BotControllerApi.dll in lib for the build.
param([switch]$ApiOnly)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
$root = Split-Path -Parent $PSScriptRoot
$cache = Join-Path $root '.cache'
# A release is already built, so it does not need the API.
$build = -not (Test-Path -LiteralPath (Join-Path $root 'server-files'))
New-Item -ItemType Directory -Force $cache | Out-Null
if ($build) { New-Item -ItemType Directory -Force (Join-Path $root 'lib') | Out-Null }

foreach ($p in (Get-Content (Join-Path $root 'versions.json') -Raw | ConvertFrom-Json).packages) {
    $isApi = $p.name -eq 'BotController (CSS API)'
    if ($ApiOnly -and -not $isApi) { continue }
    $zip = Join-Path $cache (Split-Path -Leaf $p.url)
    if (-not (Test-Path $zip)) {
        Write-Host "Downloading $($p.name) $($p.version)"
        try { Invoke-WebRequest $p.url -OutFile "$zip.part" -UseBasicParsing }
        catch { throw "$($p.name) could not be downloaded. Check your internet connection and try again. ($($_.Exception.Message))" }
        Move-Item "$zip.part" $zip -Force
    }
    $hash = (Get-FileHash $zip -Algorithm SHA256).Hash
    if ($hash -ne $p.sha256) {
        Remove-Item $zip
        throw "$($p.name): hash is $hash, expected $($p.sha256). The download was removed."
    }
    if ($isApi -and $build) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $archive = [IO.Compression.ZipFile]::OpenRead($zip)
        try {
            $entry = $archive.Entries | Where-Object Name -eq 'BotControllerApi.dll'
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $root 'lib\BotControllerApi.dll'), $true)
        } finally { $archive.Dispose() }
    }
}
Write-Host 'Packages are ready.'
