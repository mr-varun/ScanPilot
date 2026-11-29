<#
.SYNOPSIS
  Builds the ScanPilot installer (Setup.exe) and update packages with Velopack.

.EXAMPLE
  ./build/release.ps1 -Version 1.0.0
  Output: artifacts/releases/ScanPilot.Desktop-win-Setup.exe (+ .nupkg and RELEASES files for auto-update)
#>
param(
    [Parameter(Mandatory)] [string] $Version,
    [string] $Runtime = "win-x64"
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $root "artifacts/publish/$Runtime"
$releases = Join-Path $root "artifacts/releases"
$Version = $Version.TrimStart("v")
$platform = if ($Runtime -eq "win-arm64") { "ARM64" } else { "x64" }

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

Write-Host "== Publishing ScanPilot $Version ($Runtime, self-contained)"
dotnet publish "$root/src/ScanPilot.App/ScanPilot.App.csproj" -c Release -r $Runtime --self-contained true `
    -p:Platform=$platform -p:Version=$Version -o $publish
if ($LASTEXITCODE) { throw "App publish failed" }
if (-not (Test-Path (Join-Path $publish "ScanPilot.exe"))) { throw "App publish produced no ScanPilot.exe in $publish" }

Write-Host "== Publishing the command line tool (scanpilot-cli.exe) next to the app"
dotnet publish "$root/src/ScanPilot.Cli/ScanPilot.Cli.csproj" -c Release -r $Runtime --self-contained true `
    -p:Version=$Version -o $publish
if ($LASTEXITCODE) { throw "CLI publish failed" }

# ScanPilot.pri holds the compiled UI; without it the app cannot open its window.
foreach ($required in "ScanPilot.exe", "ScanPilot.dll", "ScanPilot.pri", "scanpilot-cli.exe", "twain/x86/ScanPilot.TwainWorker32.exe", "twain/x64/ScanPilot.TwainWorker64.exe") {
    if (-not (Test-Path (Join-Path $publish $required))) { throw "Missing from publish output: $required" }
}

Write-Host "== Packing installer with Velopack"
dotnet tool restore
# packId differs from the app-data folder (%LocalAppData%\ScanPilot) so uninstalling never deletes
# the user's settings, library or logs.
dotnet vpk pack --packId ScanPilot.Desktop --packVersion $Version --packDir $publish --mainExe ScanPilot.exe `
    --packTitle ScanPilot --packAuthors "ScanPilot contributors" --icon "$root/src/ScanPilot.App/Assets/ScanPilot.ico" `
    --outputDir $releases
if ($LASTEXITCODE) { throw "vpk pack failed" }

Get-ChildItem $releases | Format-Table Name, @{ n = "MB"; e = { [math]::Round($_.Length / 1MB, 1) } }
