# Local build: same build + pack as CI (.github/workflows/BuildCI.ps1), then copy the packages
# to $env:localNuget and optionally push them to nuget.org by hand ($env:nugetKey).
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

& "$root\.github\workflows\BuildCI.ps1"

$nupkg = Get-ChildItem "$root\TqkLibrary.Scrcpy\bin\Release\*.nupkg" | Select-Object -First 1
$nupkgWpf = Get-ChildItem "$root\TqkLibrary.Scrcpy.Wpf\bin\Release\*.nupkg" | Select-Object -First 1

if (![string]::IsNullOrWhiteSpace($env:localNuget)) {
    Copy-Item $nupkg.FullName -Destination $env:localNuget -Force
    Copy-Item $nupkgWpf.FullName -Destination $env:localNuget -Force
}
if (![string]::IsNullOrWhiteSpace($env:nugetKey)) {
    Write-Host "Enter to push nuget"; pause; Write-Host "enter to confirm"; pause
    nuget push $nupkg.FullName -ApiKey $env:nugetKey -Source https://api.nuget.org/v3/index.json
    nuget push $nupkgWpf.FullName -ApiKey $env:nugetKey -Source https://api.nuget.org/v3/index.json
}
