<#
Compiles the panel in the hud folder for the Workshop. The result is the addon "peeklab_hud", which the Workshop Tools can publish.

Needs the CS2 Workshop Tools: in CS2, Settings > "Install Counter-Strike Workshop Tools". They compile only inside the installed game,
so this writes to the folders content\csgo_addons\peeklab_hud and game\csgo_addons\peeklab_hud there, and nowhere else in it.
#>
param([string]$GameDir)  # The CS2 folder. Normally found through Steam
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $GameDir) {
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam').SteamPath
    $libraries = Select-String -Path (Join-Path $steam 'steamapps\libraryfolders.vdf') -Pattern '"path"\s+"(.+?)"' | ForEach-Object { $_.Matches[0].Groups[1].Value.Replace('\\', '\') }
    $GameDir = $libraries | ForEach-Object { Join-Path $_ 'steamapps\common\Counter-Strike Global Offensive' } | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $GameDir) { throw 'CS2 was not found. Use -GameDir <folder>.' }
}
$compiler = Join-Path $GameDir 'game\bin\win64\resourcecompiler.exe'
if (-not (Test-Path $compiler)) { throw 'The Workshop Tools are missing. In CS2: Settings > "Install Counter-Strike Workshop Tools".' }

$content = Join-Path $GameDir 'content\csgo_addons\peeklab_hud'
$game = Join-Path $GameDir 'game\csgo_addons\peeklab_hud'
$parts = @{ 'layout' = '*.xml'; 'styles' = '*.css' }
New-Item -ItemType Directory -Force $game | Out-Null
Copy-Item (Join-Path $root 'hud\addoninfo.txt') $game -Force
# With old output, the compiler can skip a file and still report success.
if (Test-Path "$game\panorama") { Remove-Item "$game\panorama" -Recurse -Force }
foreach ($part in $parts.Keys) {
    $to = Join-Path $content "panorama\$part\custom_game"
    New-Item -ItemType Directory -Force $to | Out-Null
    foreach ($file in Get-ChildItem (Join-Path $root "hud\$part") -Filter $parts[$part]) {
        Copy-Item $file.FullName $to -Force
        & $compiler -i (Join-Path $to $file.Name) -f -r
        if ($LASTEXITCODE) { throw "$($file.Name) did not compile. The reason is above." }
    }
}
foreach ($file in 'layout\custom_game\peeklab_hud.vxml_c', 'styles\custom_game\peeklab_hud.vcss_c') {
    if (-not (Test-Path "$game\panorama\$file")) { throw "The compiler made no $file." }
}
Write-Host "`nReady to publish: $game"
