# Cut a release: regenerate CHANGELOG.md for the version, commit it and create the tag vM.N.P.
# Pushing the tag triggers .github/workflows/release.yml, which builds and publishes it.
#
# Usage (from repo root, on a clean master):
#   .\Release.ps1 -Version 5.0.0          # commit + tag, push them yourself
#   .\Release.ps1 -Version 5.0.0 -Push    # also push master, then the tag

param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,
    [switch]$Push
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$tag = "v$Version"

$branch = git rev-parse --abbrev-ref HEAD
if ($LASTEXITCODE -ne 0) { throw "git rev-parse failed" }
if ($branch -ne 'master') { throw "Release from master only (current branch: $branch)" }
$dirty = git status --porcelain
if ($LASTEXITCODE -ne 0) { throw "git status failed" }
if ($dirty) { throw "Working tree is not clean" }
if (git tag --list $tag) { throw "Tag $tag already exists" }
if ($Push) {
    $remoteTag = git ls-remote --tags origin "refs/tags/$tag"
    if ($LASTEXITCODE -ne 0) { throw "git ls-remote failed" }
    if ($remoteTag) { throw "Tag $tag already exists on origin" }
}

& "$PSScriptRoot\Changelog.ps1" -Version $Version
if ($LASTEXITCODE -ne 0) { throw "Changelog.ps1 failed (exit $LASTEXITCODE)" }

Write-Host ""
Write-Host "About to release $Version" -ForegroundColor Yellow
Write-Host "  commit : docs(changelog): release $Version"
Write-Host "  tag    : $tag"
if ($Push) { Write-Host "  push   : master, then $tag (triggers the CI release)" }
$answer = Read-Host "Type 'y' to proceed"
if ($answer -ne 'y') {
    git checkout -- CHANGELOG.md
    Write-Host "Aborted, CHANGELOG.md restored."
    return
}

git add CHANGELOG.md
if ($LASTEXITCODE -ne 0) { throw "git add failed" }
git diff --cached --quiet
if ($LASTEXITCODE -ne 0) {
    git commit -m "docs(changelog): release $Version"
    if ($LASTEXITCODE -ne 0) { throw "git commit failed (exit $LASTEXITCODE)" }
}

git tag $tag
if ($LASTEXITCODE -ne 0) { throw "git tag failed (exit $LASTEXITCODE)" }

if ($Push) {
    git push origin master
    if ($LASTEXITCODE -ne 0) { throw "git push of master failed (exit $LASTEXITCODE)" }
    git push origin $tag
    if ($LASTEXITCODE -ne 0) { throw "git push of $tag failed (exit $LASTEXITCODE)" }
    Write-Host "Pushed. The CI release build for $tag should start."
} else {
    Write-Host "Committed and tagged. To publish: git push origin master; git push origin $tag"
}
