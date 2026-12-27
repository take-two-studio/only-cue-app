<#
.SYNOPSIS
  Fails unless File Explorer shows every top-level item of a folder in its zip (#925).

.DESCRIPTION
  tar and other unzippers read archives that File Explorer shows as empty, so
  extracting the zip with them does not prove that users can open it.
#>
param(
    [Parameter(Mandatory = $true)][string]$Source,
    [Parameter(Mandatory = $true)][string]$Zip
)

$ErrorActionPreference = "Stop"

$expected = @(Get-ChildItem $Source -Force -Name)
$folder = (New-Object -ComObject Shell.Application).Namespace((Resolve-Path $Zip).ProviderPath)
if ($null -eq $folder) { throw "File Explorer cannot open $Zip" }
$shown = @($expected | Where-Object { $null -ne $folder.ParseName($_) }).Count
if ($expected.Count -eq 0 -or $shown -ne $expected.Count) {
    throw "File Explorer shows $shown of $($expected.Count) items in $Zip"
}
