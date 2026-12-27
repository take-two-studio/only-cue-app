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
# bsdtar (in Windows 10+) writes portable forward-slash entry names; Windows
# PowerShell 5.1's Compress-Archive writes backslashes, which other unzippers mangle.
# Pin the system bsdtar: a GNU tar earlier on PATH (Git Bash) cannot write zip.
$tar = Join-Path $env:SystemRoot "System32\tar.exe"
if (Test-Path $tar) {
    & $tar -a -c -f $Zip -C $Source .
    if ($LASTEXITCODE -ne 0) { throw "tar failed ($LASTEXITCODE)" }
}
else {
    Compress-Archive -Path (Join-Path $Source "*") -DestinationPath $Zip
}
if (-not (Test-Path $Zip)) { throw "No archive was written: $Zip" }
