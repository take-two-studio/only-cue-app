<#
.SYNOPSIS
  Builds a self-contained, unpackaged OnlyCue for Windows and zips it (spec W7).

.DESCRIPTION
  Produces windows/dist/OnlyCue-<version>-win-x64.zip. The folder runs as-is:
  OnlyCue.exe carries the .NET runtime and the Windows App SDK, so the target
  machine needs no install. MSIX + signing waits on a certificate.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File windows/scripts/publish.ps1
  powershell -ExecutionPolicy Bypass -File windows/scripts/publish.ps1 -Version 0.2.0
#>
param(
    [string]$Version = "",
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$windows = Split-Path -Parent $PSScriptRoot
$project = Join-Path $windows "OnlyCue.App/OnlyCue.App.csproj"
$dist = Join-Path $windows "dist"
$out = Join-Path $dist "OnlyCue"

if ($Version -eq "") {
    [xml]$csproj = Get-Content $project
    $Version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
}

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $dist | Out-Null

dotnet publish $project `
    --configuration $Configuration `
    --runtime win-x64 `
    --self-contained true `
    -p:Version=$Version `
    -p:PublishReadyToRun=false `
    --output $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

$zip = Join-Path $dist "OnlyCue-$Version-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
# bsdtar (in Windows 10+) writes portable forward-slash entry names; Windows
# PowerShell 5.1's Compress-Archive writes backslashes, which other unzippers mangle.
# Pin the system bsdtar: a GNU tar earlier on PATH (Git Bash) cannot write zip.
$tar = Join-Path $env:SystemRoot "System32\tar.exe"
if (Test-Path $tar) {
    & $tar -a -c -f $zip -C $out .
    if ($LASTEXITCODE -ne 0) { throw "tar failed ($LASTEXITCODE)" }
}
else {
    Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zip
}
if (-not (Test-Path $zip)) { throw "No archive was written: $zip" }
Write-Host "Built $zip"
