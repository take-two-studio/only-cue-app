<#
.SYNOPSIS
  Zips the contents of a published app folder (spec W7). Called by publish.ps1.
#>
param(
    [Parameter(Mandatory = $true)][string]$Source,
    [Parameter(Mandatory = $true)][string]$Zip
)

$ErrorActionPreference = "Stop"

if (Test-Path $Zip) { Remove-Item $Zip -Force }
# Name the items instead of packing ".": that prefixes every entry with "./", and
# File Explorer then shows the zip as empty (#925).
$items = @(Get-ChildItem $Source -Force -Name)
# bsdtar (in Windows 10+) writes portable forward-slash entry names; Windows
# PowerShell 5.1's Compress-Archive writes backslashes, which other unzippers mangle.
# Pin the system bsdtar: a GNU tar earlier on PATH (Git Bash) cannot write zip.
$tar = Join-Path $env:SystemRoot "System32\tar.exe"
if (Test-Path $tar) {
    & $tar -a -c -f $Zip -C $Source $items
    if ($LASTEXITCODE -ne 0) { throw "tar failed ($LASTEXITCODE)" }
}
else {
    Compress-Archive -Path (Join-Path $Source "*") -DestinationPath $Zip
}
if (-not (Test-Path $Zip)) { throw "No archive was written: $Zip" }
& (Join-Path $PSScriptRoot "check-zip.ps1") -Source $Source -Zip $Zip
