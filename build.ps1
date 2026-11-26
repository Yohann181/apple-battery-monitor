# Builds, tests and packages Apple Battery Monitor on Windows (needs the .NET 10 SDK).
#
#   .\build.ps1            tests + self-contained executables for x64 and ARM64
#   .\build.ps1 -Compact   experimental trimmed executables (~51 MB instead of ~130 MB)
param([switch]$Compact)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version | Select-Object -First 1
$release = 'artifacts/release'
Remove-Item -Recurse -Force $release, 'artifacts/publish' -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $release | Out-Null

Write-Host '== Tests'
dotnet test --project tests/AppleBatteryMonitor.Core.Tests -c Release
if ($LASTEXITCODE -ne 0) { throw 'Tests en échec' }

$extra = @()
$suffix = ''
if ($Compact) { $extra += '-p:Compact=true'; $suffix = '-compact' }

foreach ($rid in 'win-x64', 'win-arm64') {
    Write-Host "== Publication $rid"
    dotnet publish src/AppleBatteryMonitor -c Release -r $rid -o "artifacts/publish/$rid" @extra
    if ($LASTEXITCODE -ne 0) { throw "Publication $rid en échec" }
    Copy-Item "artifacts/publish/$rid/AppleBatteryMonitor.exe" "$release/AppleBatteryMonitor-$version-$rid$suffix.exe"
}

Get-ChildItem "$release/*.exe" | Get-FileHash -Algorithm SHA256 |
    ForEach-Object { "$($_.Hash.ToLower())  $(Split-Path $_.Path -Leaf)" } |
    Set-Content "$release/SHA256SUMS.txt"
Write-Host '== Terminé'
Get-ChildItem $release
