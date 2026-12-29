# CI build script: native (x64 + Win32) + managed pack of BOTH packages
# (TqkLibrary.Scrcpy + TqkLibrary.Scrcpy.Wpf). NO nuget push -- release.yml handles publishing
# (GitHub Release asset + optional nuget.org). Resolves the repo root from this script's
# location, so it can be invoked from anywhere.
$ErrorActionPreference = 'Stop'
# Quiet the .NET first-run experience/telemetry so freshly installed tools do not
# print a banner to stdout that would contaminate captured command output.
$env:DOTNET_NOLOGO = 'true'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = 'true'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Set-Location $root

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) { throw "vswhere not found at $vswhere" }
$msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($msbuild)) { throw "MSBuild not found via vswhere (install C++ workload)" }
Write-Host "MSBuild: $msbuild"

if (-not (Get-Command dotnet-gitversion -ErrorAction SilentlyContinue)) {
    # Pinned to the GitVersion.MsBuild version: 7.x rejects GitVersion.yml and '/output json'.
    dotnet tool install -g GitVersion.Tool --version 6.7.0 | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "GitVersion.Tool install failed" }
    $env:PATH = "$env:PATH;$env:USERPROFILE\.dotnet\tools"
}
# GitVersion stdout can be preceded by log lines on a fresh runner, and the freshly
# installed tool may even exit non-zero on its first call. Relax the error preference
# for the call (so a non-zero native exit does not terminate the script), capture all
# output, then slice out the JSON object so parsing is robust regardless of noise.
$eap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
$gvRaw = (dotnet-gitversion /output json 2>&1 | Out-String)
$ErrorActionPreference = $eap
$jsonStart = $gvRaw.IndexOf('{'); $jsonEnd = $gvRaw.LastIndexOf('}')
if ($jsonStart -lt 0 -or $jsonEnd -le $jsonStart) {
    Write-Host "GitVersion raw output:`n$gvRaw"
    throw "dotnet-gitversion produced no JSON output"
}
$gv = $gvRaw.Substring($jsonStart, ($jsonEnd - $jsonStart + 1)) | ConvertFrom-Json
$verMajor = [int]$gv.Major; $verMinor = [int]$gv.Minor; $verPatch = [int]$gv.Patch
$commits = [int]$gv.CommitsSinceVersionSource
# Same rule as SetVersionFromGitVersion in ProjectBuildProperties.targets
$version = "$($gv.MajorMinorPatch)"
if ($commits -ne 0) { $version = "$version-dev.$commits" }
Write-Host "Version: $version"

$header = @'
#pragma once
#define VER_FILE_MAJOR    {0}
#define VER_FILE_MINOR    {1}
#define VER_FILE_BUILD    {2}
#define VER_FILE_REVISION 0
#define VER_FILEVERSION_STR    "{0}.{1}.{2}.0"
#define VER_PRODUCTVERSION_STR "{3}"
'@ -f $verMajor, $verMinor, $verPatch, $version
[System.IO.File]::WriteAllText("$root\TqkLibrary.ScrcpyNative\version.generated.h", $header + "`r`n", (New-Object System.Text.UTF8Encoding($false)))

Remove-Item -Recurse -Force .\x64\Release\** -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force .\x86\Release\** -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force .\TqkLibrary.Scrcpy\bin\Release\** -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force .\TqkLibrary.Scrcpy.Wpf\bin\Release\** -ErrorAction SilentlyContinue

# Restore native NuGet packages (vcxproj imports FFmpeg props/targets) before building
Write-Host "Restoring TqkLibrary.Scrcpy.sln ..."
nuget restore .\TqkLibrary.Scrcpy.sln | Out-Host
if ($LASTEXITCODE -ne 0) { throw "nuget restore failed" }

$nativeProj = "$root\TqkLibrary.ScrcpyNative\TqkLibrary.ScrcpyNative.vcxproj"
foreach ($platform in @('x64','Win32')) {
    Write-Host "Building native $platform ..."
    & $msbuild $nativeProj /t:Rebuild /p:Configuration=Release /p:Platform=$platform /p:SolutionDir="$root\" /v:minimal /nologo
    if ($LASTEXITCODE -ne 0) { throw "Native build failed ($platform)" }
}

dotnet pack .\TqkLibrary.Scrcpy\TqkLibrary.Scrcpy.csproj -c Release -o .\TqkLibrary.Scrcpy\bin\Release
if ($LASTEXITCODE -ne 0) { throw "dotnet pack failed (TqkLibrary.Scrcpy)" }
$nupkg = Get-ChildItem .\TqkLibrary.Scrcpy\bin\Release\*.nupkg | Select-Object -First 1
Write-Host "Packed: $($nupkg.Name)"

dotnet pack .\TqkLibrary.Scrcpy.Wpf\TqkLibrary.Scrcpy.Wpf.csproj -c Release -o .\TqkLibrary.Scrcpy.Wpf\bin\Release
if ($LASTEXITCODE -ne 0) { throw "dotnet pack failed (TqkLibrary.Scrcpy.Wpf)" }
$nupkgWpf = Get-ChildItem .\TqkLibrary.Scrcpy.Wpf\bin\Release\*.nupkg | Select-Object -First 1
Write-Host "Packed: $($nupkgWpf.Name)"
