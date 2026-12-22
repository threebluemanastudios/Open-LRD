#!/usr/bin/env pwsh
# Runs every OPEN-LRD verification suite in one command so forgetting a runner is impossible.
# Usage: ./eng/verify.ps1 [-SkipScaleGate] [-SkipDesktop]
[CmdletBinding()]
param(
    [switch]$SkipScaleGate,
    [switch]$SkipDesktop
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $isWindows = [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([System.Runtime.InteropServices.OSPlatform]::Windows)
    $windowsTargeting = if ($isWindows) { @() } else { @('-p:EnableWindowsTargeting=true') }

    $steps = [System.Collections.Generic.List[object]]::new()
    $steps.Add(@{ Name = 'Build solution (Debug)'; Args = @('build', 'OPEN-LRD.slnx') + $windowsTargeting })
    $steps.Add(@{ Name = 'Smoke suite'; Args = @('run', '--project', 'OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj') })
    if (-not $SkipScaleGate) {
        $steps.Add(@{ Name = 'Smoke suite (scale gate)'; Args = @('run', '--project', 'OPEN-LRD.SmokeTests/OPEN-LRD.SmokeTests.csproj', '--', '--scale-gate') })
    }
    if (-not $SkipDesktop -and $isWindows) {
        $steps.Add(@{ Name = 'Desktop tests'; Args = @('run', '--project', 'OPEN-LRD.Desktop/Tests/OPEN-LRD.Desktop.Tests.csproj') })
    }
    $steps.Add(@{ Name = 'ModelFormats tests'; Args = @('run', '--project', 'OPEN-LRD.ModelFormats.Tests/OPEN-LRD.ModelFormats.Tests.csproj') })
    $steps.Add(@{ Name = 'ModelInspector tests'; Args = @('run', '--project', 'tools/ModelInspector.Tests/ModelInspector.Tests.csproj') })
    $steps.Add(@{ Name = 'HardInspector tests'; Args = @('run', '--project', 'tools/HardInspector.Tests/HardInspector.Tests.csproj') })

    foreach ($step in $steps) {
        Write-Host ""
        Write-Host "=== $($step.Name)" -ForegroundColor Cyan
        & dotnet @($step.Args)
        if ($LASTEXITCODE -ne 0) {
            Write-Host "FAILED: $($step.Name) exited with code $LASTEXITCODE" -ForegroundColor Red
            exit $LASTEXITCODE
        }
    }
    Write-Host ""
    Write-Host "All verification suites passed." -ForegroundColor Green
}
finally {
    Pop-Location
}
