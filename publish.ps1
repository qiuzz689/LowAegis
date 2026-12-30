#requires -Version 5.1
<#
.SYNOPSIS
    Publish LowAegis as a self-contained single-file win-x64 executable.
.PARAMETER Dotnet
    Path to the dotnet executable. Defaults to $env:DOTNET or "dotnet" on PATH.
.PARAMETER Output
    Output directory. Defaults to artifacts\publish.
#>
param(
    [string]$Dotnet = $(if ($env:DOTNET) { $env:DOTNET } else { 'dotnet' }),
    [string]$Output = (Join-Path $PSScriptRoot 'artifacts\publish')
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$proj = Join-Path $root 'src\LowAegis\LowAegis.csproj'

try {
    & $Dotnet publish $proj -c Release -r win-x64 --self-contained true -o $Output `
        /p:PublishSingleFile=true /p:EnableCompressionInSingleFile=true `
        /p:DebugType=None /p:DebugSymbols=false
    exit $LASTEXITCODE
}
catch {
    Write-Error "Unable to run dotnet. Install the .NET 8 SDK or pass -Dotnet <path>: $($_.Exception.Message)"
    exit 1
}
