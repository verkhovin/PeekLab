# Starts a release: puts a version tag on what is on GitHub. GitHub then builds and tests the zip, and makes a draft of the release.
# Nobody else sees the draft until a person publishes it. This needs write access to the repository, and uses your own Git login.
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$')][string]$Version,
    [switch]$Anyway  # Also when this folder has changes that are not committed. They will not be in the release
)
$ErrorActionPreference = 'Stop'
$tag = "v$Version"
$root = Split-Path -Parent $PSScriptRoot
function Invoke-Git {
    $answer = & git -C $root @args
    if ($LASTEXITCODE) { throw "This did not work: git $args" }
    $answer
}

try {
    Invoke-Git fetch --quiet origin main
    if ((Invoke-Git rev-parse --abbrev-ref HEAD) -ne 'main') { throw 'Releases are made from the branch main. Switch to it first.' }
    if ((Invoke-Git rev-parse HEAD) -ne (Invoke-Git rev-parse origin/main)) { throw 'This folder and GitHub do not have the same commits. Push or pull first.' }
    $changes = @(Invoke-Git status --porcelain)
    if ($changes -and -not $Anyway) { throw "These changes are not committed, so they would not be in the release:`n$($changes -join "`n")`n`n  Commit them, or add -Anyway to release without them." }
    if ((Invoke-Git tag --list $tag) -or (Invoke-Git ls-remote --tags origin "refs/tags/$tag")) { throw "Version $Version already exists. Choose a new number." }

    Invoke-Git tag -a $tag -m "PeekLab $Version"
    try { Invoke-Git push --quiet origin "refs/tags/$tag" }
    catch { Invoke-Git tag -d $tag | Out-Null; throw }
} catch {
    Write-Host "`n  $($_.Exception.Message)`n" -ForegroundColor Red
    exit 1
}

$page = 'https://github.com/' + [regex]::Match((Invoke-Git remote get-url origin), 'github\.com[:/](.+?)(\.git)?$').Groups[1].Value
Write-Host @"

  GitHub now builds PeekLab $Version. This takes a few minutes.
  Progress:  $page/actions
  The draft: $page/releases

  Download the zip from the draft and try it. Then press Edit and Publish release.
"@
