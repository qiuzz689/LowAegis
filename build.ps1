#requires -Version 5.1
<#
.SYNOPSIS
    Build LowAegis.
.PARAMETER Release
    Build the Release configuration instead of Debug.
.PARAMETER Dotnet
    Path to the dotnet executable. Defaults to $env:DOTNET or "dotnet" on PATH.
#>
param(
    [switch]$Release,
    [string]$Dotnet = $(if ($env:DOTNET) { $env:DOTNET } else { 'dotnet' })
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$proj = Join-Path $root 'src\LowAegis\LowAegis.csproj'
$cfg = if ($Release) { 'Release' } else { 'Debug' }

try {
    & $Dotnet build $proj -c $cfg
    exit $LASTEXITCODE
}
catch {
    Write-Error "Unable to run dotnet. Install the .NET 8 SDK or pass -Dotnet <path>: $($_.Exception.Message)"
    exit 1
}
