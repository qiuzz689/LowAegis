#requires -Version 5.1
<#
.SYNOPSIS
    Build and run LowAegis tests.
.DESCRIPTION
    Run from an elevated PowerShell for full coverage. EngineTests needs at least
    16 logical processors and skips itself otherwise. The boot-reservation test is
    opt-in because it temporarily edits BCD; pass -IncludeBoot to enable it.
.PARAMETER IncludeBoot
    Also test ReservedCpuSets boot reservation (modifies BCD and restores it).
.PARAMETER SkipEngine
    Skip the process/thread scheduling integration test.
.PARAMETER Dotnet
    Path to the dotnet executable. Defaults to $env:DOTNET or "dotnet" on PATH.
#>
param(
    [switch]$IncludeBoot,
    [switch]$SkipEngine,
    [string]$Dotnet = $(if ($env:DOTNET) { $env:DOTNET } else { 'dotnet' })
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$failed = 0

function Invoke-Suite {
    param([string]$Name, [string]$Project, [string[]]$Arguments = @())
    Write-Host "=== $Name ===" -ForegroundColor Cyan
    $runArgs = @('run', '--project', (Join-Path $root $Project), '-c', 'Debug')
    if ($Arguments.Count -gt 0) {
        $runArgs += '--'
        $runArgs += $Arguments
    }
    & $Dotnet @runArgs
    if ($LASTEXITCODE -ne 0) {
        Write-Host "FAILED: $Name" -ForegroundColor Red
        $script:failed++
    }
}

try {
    Write-Host '=== Build ===' -ForegroundColor Cyan
    & $Dotnet build (Join-Path $root 'src\LowAegis\LowAegis.csproj') -c Debug
    if ($LASTEXITCODE -ne 0) {
        Write-Host 'Build failed.' -ForegroundColor Red
        exit 1
    }

    Invoke-Suite 'Preset tests' 'tests\PresetTests\PresetTests.csproj'
    Invoke-Suite 'Functional tests' 'tests\FunctionalTests\FunctionalTests.csproj'

    $isoArgs = if ($IncludeBoot) { @('--include-boot') } else { @() }
    Invoke-Suite 'Isolation tests' 'tests\IsolationTests\IsolationTests.csproj' $isoArgs

    if (-not $SkipEngine) {
        Invoke-Suite 'Engine integration tests' 'tests\EngineTests\EngineTests.csproj'
    }

    Write-Host ''
    if ($failed -eq 0) {
        Write-Host 'ALL TEST SUITES PASSED' -ForegroundColor Green
    }
    else {
        Write-Host "$failed TEST SUITE(S) FAILED" -ForegroundColor Red
    }
    exit $failed
}
catch {
    Write-Error "Unable to run tests. Install the .NET 8 SDK or pass -Dotnet <path>: $($_.Exception.Message)"
    exit 1
}
