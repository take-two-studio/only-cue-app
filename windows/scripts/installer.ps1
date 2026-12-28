<#
.SYNOPSIS
  Builds OnlyCue-<version>-Setup.exe from a published app folder (spec W7, #928).
  Called by publish.ps1.

.DESCRIPTION
  Needs Inno Setup 7: winget install JRSoftware.InnoSetup.7

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File windows/scripts/installer.ps1 -Source windows/dist/OnlyCue -Version 0.32.0 -Output windows/dist
#>
param(
    [Parameter(Mandatory = $true)][string]$Source,
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$Output,
    # The tests install under another name, id and file type.
    [string]$AppName = "OnlyCue",
    [string]$AppId = "73B54D19-9806-4B9C-B659-CEE4058DBAA3",
    [string]$Extension = ".cuelist",
    [string]$FileType = "OnlyCue.cuelist"
)

$ErrorActionPreference = "Stop"

$iscc = @("$env:LOCALAPPDATA\Programs", $env:ProgramFiles) |
    ForEach-Object { Join-Path $_ "Inno Setup 7\ISCC.exe" } |
    Where-Object { Test-Path $_ } |
    Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 7 is missing. Run: winget install JRSoftware.InnoSetup.7" }

# ISCC reads relative paths from the folder of the .iss file.
$Source = (Resolve-Path $Source).ProviderPath
$Output = (Resolve-Path $Output).ProviderPath
$script = Join-Path (Split-Path -Parent $PSScriptRoot) "installer\OnlyCue.iss"
& $iscc /Qp "/DAppName=$AppName" "/DAppId=$AppId" "/DExtension=$Extension" "/DFileType=$FileType" "/DAppVersion=$Version" "/DSource=$Source" "/DOutput=$Output" $script
if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)" }
Write-Host "Built $(Join-Path $Output "OnlyCue-$Version-Setup.exe")"
