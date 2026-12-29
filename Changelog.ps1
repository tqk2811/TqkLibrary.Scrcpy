# Regenerate CHANGELOG.md from Conventional Commits using git-cliff.
#
# Usage (run from repo root):
#   .\Changelog.ps1                 # full CHANGELOG.md (all tags + Unreleased)
#   .\Changelog.ps1 -Latest         # print only the latest released section
#   .\Changelog.ps1 -Unreleased     # print only commits since the last tag
#   .\Changelog.ps1 -Version 5.0.0  # label the untagged commits as 5.0.0 (used by Release.ps1)
#
# Prefers a locally installed 'git-cliff'; falls back to 'npx git-cliff'
# (requires Node.js). Install git-cliff for speed: winget install git-cliff

param(
    [switch]$Latest,
    [switch]$Unreleased,
    # Floor for the full changelog: only commits after this tag are listed. Older releases are
    # frozen in docs/Changelog-4.x.md. Pass '' to include the full history.
    [string]$Since = 'v4.1.0',
    # Version about to be released: the untagged commits get its heading instead of Unreleased.
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# Pick the git-cliff runner: native binary first, npx as fallback.
$cliffArgs = @('--config', "$PSScriptRoot\cliff.toml")
if ($Version) { $cliffArgs += @('--tag', "v$Version") }

if ($Latest) {
    $cliffArgs += @('--latest')
}
elseif ($Unreleased) {
    $cliffArgs += @('--unreleased')
}
else {
    $cliffArgs += @('--output', "$PSScriptRoot\CHANGELOG.md")
    # Limit the full changelog to releases after $Since (positional commit range, must come last).
    if ($Since) { $cliffArgs += "$Since..HEAD" }
}

$native = Get-Command git-cliff -ErrorAction SilentlyContinue
if ($native) {
    Write-Host "Using git-cliff: $($native.Source)"
    & git-cliff @cliffArgs
}
else {
    $npx = Get-Command npx -ErrorAction SilentlyContinue
    if (-not $npx) {
        Write-Host "Neither 'git-cliff' nor 'npx' was found."
        Write-Host "Install one of:"
        Write-Host "  winget install git-cliff        (recommended, Windows)"
        Write-Host "  cargo install git-cliff"
        Write-Host "  npm  install -g git-cliff        (provides npx fallback)"
        exit 1
    }
    Write-Host "git-cliff not on PATH; falling back to 'npx -y git-cliff@latest'"
    & npx -y git-cliff@latest @cliffArgs
}

if ($LASTEXITCODE -ne 0) {
    Write-Host "git-cliff failed (exit $LASTEXITCODE)."
    exit $LASTEXITCODE
}

if (-not ($Latest -or $Unreleased)) {
    Write-Host "CHANGELOG.md regenerated. To release it, use .\Release.ps1 -Version M.N.P"
}
