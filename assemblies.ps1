#!/usr/bin/env pwsh
#
# Infrastructure 어셈블리 빌드 스크립트
#
# 설명:
#   HandStack 프로젝트의 Infrastructure 레이어에 속하는 핵심 어셈블리
#   (HandStack.Core, HandStack.Data, HandStack.Web)를 Debug/Release 양쪽
#   구성으로 빌드하여 Assemblies 디렉터리에 출력합니다.
#   빌드 전에 어셈블리 서명을 활성화하고, 빌드 완료 후 비활성화합니다.
#
# 사전 조건:
#   - PowerShell 7 이상 (pwsh)
#   - .NET SDK (dotnet CLI)
#   - Node.js (signassembly.js 실행용)
#
# 사용법:
#   Windows: ./assemblies.ps1 또는 pwsh ./assemblies.ps1
#   macOS/Linux: ./assemblies.ps1 또는 pwsh ./assemblies.ps1
#   서명 키(.snk)가 없는 환경에서 서명 없이 만들려면: ./assemblies.ps1 -AllowUnsigned
#
# 동작:
#   임시 폴더에 Debug/Release를 모두 빌드하고 전부 성공했을 때만
#   3.Infrastructure/Assemblies를 교체합니다. 실패하면 기존 DLL을 그대로 둡니다.

param(
    [switch]$AllowUnsigned
)

$ErrorActionPreference = "Stop"
$OutputEncoding = [System.Text.Encoding]::UTF8
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

function Test-CommandExists {
    param([string]$CommandName)
    $null -ne (Get-Command $CommandName -ErrorAction SilentlyContinue)
}

function Invoke-ExternalCommand {
    param(
        [string]$Command,
        [string[]]$Arguments,
        [string]$ErrorMessage
    )

    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw $ErrorMessage
    }
}

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $scriptRoot

# Assemblies 출력 루트 디렉터리
$assembliesDir = [System.IO.Path]::Combine("3.Infrastructure", "Assemblies")

# 빌드 중간 결과를 모으는 임시 디렉터리 (전부 성공하면 Assemblies로 교체)
$stagingDir = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), "handstack-assemblies-" + [System.Guid]::NewGuid().ToString("N"))

# Debug/Release 출력 디렉터리
$debugOutputDir = [System.IO.Path]::Combine($stagingDir, "Debug")
$releaseOutputDir = [System.IO.Path]::Combine($stagingDir, "Release")

# 빌드 대상 프로젝트
$projectNames = @(
    "HandStack.Core",
    "HandStack.Data",
    "HandStack.Web"
)

$signingEnabled = $false

try {
    if (-not (Test-CommandExists "node")) {
        throw "node 명령을 찾을 수 없습니다."
    }

    if (-not (Test-CommandExists "dotnet")) {
        throw "dotnet 명령을 찾을 수 없습니다."
    }

    # 어셈블리 서명 활성화 (실패해도 finally에서 원복하도록 먼저 표시)
    Write-Host "[assemblies] 어셈블리 서명 활성화 중..."
    $signingEnabled = $true
    $signArguments = @("signassembly.js", "true")
    if ($AllowUnsigned) {
        $signArguments += "--allow-unsigned"
    }
    Invoke-ExternalCommand -Command "node" -Arguments $signArguments -ErrorMessage "어셈블리 서명 활성화 실패 (서명 키가 없으면 -AllowUnsigned 로 서명 없이 진행할 수 있습니다)"

    # Debug 구성 빌드
    Write-Host "[assemblies] Debug 구성 빌드 시작..."
    foreach ($project in $projectNames) {
        $projectPath = [System.IO.Path]::Combine("3.Infrastructure", $project, "$project.csproj")
        Write-Host "  빌드 중: $projectPath"
        Invoke-ExternalCommand -Command "dotnet" -Arguments @("build", "--configuration", "Debug", $projectPath, "--output", $debugOutputDir) -ErrorMessage "Debug 빌드 실패: $projectPath"
    }
    Write-Host "[assemblies] Debug 구성 빌드 완료"

    # Release 구성 빌드
    Write-Host "[assemblies] Release 구성 빌드 시작..."
    foreach ($project in $projectNames) {
        $projectPath = [System.IO.Path]::Combine("3.Infrastructure", $project, "$project.csproj")
        Write-Host "  빌드 중: $projectPath"
        Invoke-ExternalCommand -Command "dotnet" -Arguments @("build", "--configuration", "Release", $projectPath, "--output", $releaseOutputDir) -ErrorMessage "Release 빌드 실패: $projectPath"
    }
    Write-Host "[assemblies] Release 구성 빌드 완료"

    # 모든 빌드가 성공했으므로 기존 Assemblies를 교체
    if (Test-Path $assembliesDir) {
        Write-Host "[assemblies] 기존 Assemblies 디렉터리 교체 중: $assembliesDir"
        Remove-Item -Path $assembliesDir -Recurse -Force
    }
    Move-Item -Path $stagingDir -Destination $assembliesDir

    Write-Host "[assemblies] 모든 어셈블리 빌드가 완료되었습니다."
}
catch {
    Write-Error $_
    exit 1
}
finally {
    if ($signingEnabled) {
        Write-Host "[assemblies] 어셈블리 서명 비활성화 중..."
        & node signassembly.js false | Out-Null
        if ($LASTEXITCODE -ne 0) {
            Write-Warning "[assemblies] 서명 원복에 실패했습니다. git status 로 3.Infrastructure/*/*.csproj 의 SignAssembly 값을 확인하세요."
        }
    }

    if (Test-Path $stagingDir) {
        Remove-Item -Path $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
    }

    Pop-Location
}
