<#
.SYNOPSIS
  Builds a self-contained, unpackaged OnlyCue for Windows and packs it as a zip and an
  installer (spec W7).

.DESCRIPTION
  Produces windows/dist/OnlyCue-<version>-win-x64.zip and
  OnlyCue-<version>-Setup.exe. The installer needs Inno Setup 7 (installer.ps1).
  The folder runs as-is:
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
& (Join-Path $PSScriptRoot "pack.ps1") -Source $out -Zip $zip
Write-Host "Built $zip"
& (Join-Path $PSScriptRoot "installer.ps1") -Source $out -Version $Version -Output $dist
