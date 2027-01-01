#!/usr/bin/env pwsh
param([string[]]$Modules)

$ErrorActionPreference = "Stop"
$OutputEncoding = [System.Text.Encoding]::UTF8
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

if ([string]::IsNullOrWhiteSpace($env:HANDSTACK_HOME)) {
    throw "HANDSTACK_HOME is not set. Run env.ps1 at the repository root first."
}

Push-Location $PSScriptRoot
try {
    if (-not $Modules) {
        $Modules = Get-ChildItem -Path "*/*.csproj" | ForEach-Object { $_.Directory.Name }
    }

    foreach ($module in $Modules) {
        Write-Host "Building $module..."
        & dotnet build "$module/$module.csproj" -c Debug
        if ($LASTEXITCODE -ne 0) {
            throw "Build failed: $module"
        }
    }

    Write-Host "Add to --modules: $($Modules -join ',')"
}
finally {
    Pop-Location
}
