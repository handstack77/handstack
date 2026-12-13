#!/usr/bin/env pwsh

param(
    [ValidateSet('win', 'linux', 'osx')]
    [string]$OsMode = 'win',

    [ValidateSet('build', 'publish')]
    [string]$ActionMode = 'build',

    [ValidateSet('Debug', 'Release')]
    [string]$ConfigurationMode = 'Release',

    [string]$ArchMode = 'x64',

    [string]$PublishPath = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$OutputEncoding = [System.Text.Encoding]::UTF8
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

function Resolve-Rid {
    param(
        [Parameter(Mandatory = $true)][string]$TargetOs,
        [Parameter(Mandatory = $true)][string]$TargetArch
    )

    switch ($TargetOs) {
        'win' {
            switch ($TargetArch) {
                'x64' { return 'win-x64' }
                'x86' { return 'win-x86' }
                'arm64' { return 'win-arm64' }
                default { throw "지원하지 않는 아키텍처입니다: $TargetOs/$TargetArch" }
            }
        }
        'linux' {
            switch ($TargetArch) {
                'x64' { return 'linux-x64' }
                'arm64' { return 'linux-arm64' }
                default { throw "지원하지 않는 아키텍처입니다: $TargetOs/$TargetArch" }
            }
        }
        'osx' {
            switch ($TargetArch) {
                'x64' { return 'osx-x64' }
                'arm64' { return 'osx-arm64' }
                default { throw "지원하지 않는 아키텍처입니다: $TargetOs/$TargetArch" }
            }
        }
        default {
            throw "지원하지 않는 OS 모드입니다: $TargetOs"
        }
    }
}

function Ensure-Directory {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        New-Item -ItemType Directory -Path $Path -Force | Out-Null
    }
}

function Remove-IfExists {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (Test-Path -LiteralPath $Path) {
        Remove-Item -LiteralPath $Path -Recurse -Force
    }
}

function Remove-PdbFiles {
    param([Parameter(Mandatory = $true)][string]$RootPath)

    if (-not (Test-Path -LiteralPath $RootPath)) {
        return
    }

    Get-ChildItem -LiteralPath $RootPath -Filter '*.pdb' -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object {
        Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue
    }
}

function Invoke-DotNet {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)

    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet 명령 실패: dotnet $($Arguments -join ' ')"
    }
}

function Invoke-Node {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)

    & node @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "node 명령 실패: node $($Arguments -join ' ')"
    }
}

function Copy-FileSet {
    param(
        [Parameter(Mandatory = $true)][string]$SourceDirectory,
        [Parameter(Mandatory = $true)][string]$Pattern,
        [Parameter(Mandatory = $true)][string]$DestinationDirectory
    )

    Ensure-Directory -Path $DestinationDirectory

    Get-ChildItem -Path $SourceDirectory -Filter $Pattern -File -ErrorAction SilentlyContinue | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination ([System.IO.Path]::Combine($DestinationDirectory, $_.Name)) -Force
    }
}

function Copy-DirectoryContents {
    param(
        [Parameter(Mandatory = $true)][string]$Source,
        [Parameter(Mandatory = $true)][string]$Destination
    )

    if (-not (Test-Path -LiteralPath $Source)) {
        return
    }

    Ensure-Directory -Path $Destination
    Get-ChildItem -LiteralPath $Source -Force -ErrorAction SilentlyContinue | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $Destination -Recurse -Force
    }
}

function Sync-DirectoryMirror {
    param(
        [Parameter(Mandatory = $true)][string]$Source,
        [Parameter(Mandatory = $true)][string]$Destination
    )

    if (-not (Test-Path -LiteralPath $Source)) {
        return
    }

    Remove-IfExists -Path $Destination
    Ensure-Directory -Path $Destination
    Get-ChildItem -LiteralPath $Source -Force -ErrorAction SilentlyContinue | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $Destination -Recurse -Force
    }
}

function Assert-NotFilesystemRoot {
    param(
        [string]$Path,
        [Parameter(Mandatory = $true)][string]$Name
    )

    if ([string]::IsNullOrWhiteSpace($Path)) {
        throw "$Name 값이 비어 있습니다."
    }

    $fullPath = [System.IO.Path]::GetFullPath($Path)
    $separators = [char[]]@([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    if ($fullPath.TrimEnd($separators) -eq [System.IO.Path]::GetPathRoot($fullPath).TrimEnd($separators)) {
        throw "$Name 이(가) 드라이브 또는 파일 시스템 루트입니다: $fullPath"
    }
}

function Assert-ExistingDirectory {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Name
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        throw "$Name 폴더를 찾을 수 없습니다: $Path"
    }
}

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $scriptRoot

try {
    if ([string]::IsNullOrWhiteSpace($env:HANDSTACK_SRC)) {
        $env:HANDSTACK_SRC = $scriptRoot
    }

    if ([string]::IsNullOrWhiteSpace($env:HANDSTACK_HOME)) {
        $env:HANDSTACK_HOME = [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($env:HANDSTACK_SRC, '..', 'build', 'handstack'))
    }

    Assert-NotFilesystemRoot -Path $env:HANDSTACK_SRC -Name 'HANDSTACK_SRC'
    Assert-ExistingDirectory -Path $env:HANDSTACK_SRC -Name 'HANDSTACK_SRC'
    Assert-NotFilesystemRoot -Path $env:HANDSTACK_HOME -Name 'HANDSTACK_HOME'

    if ([string]::IsNullOrWhiteSpace($PublishPath)) {
        $PublishPath = [System.IO.Path]::Combine($env:HANDSTACK_SRC, '..', 'publish', "$OsMode-$ArchMode")
    }

    $PublishPath = [System.IO.Path]::GetFullPath($PublishPath)
    Assert-NotFilesystemRoot -Path $PublishPath -Name 'PublishPath'
    $rid = Resolve-Rid -TargetOs $OsMode -TargetArch $ArchMode
    $optimizeFlag = if ($ConfigurationMode -eq 'Debug') { 'false' } else { 'true' }
    $symbolOptions = if ($ConfigurationMode -eq 'Release') {
        @(
            '-p:DebugType=none'
            '-p:DebugSymbols=false'
            '-p:CopyOutputSymbolsToPublishDirectory=false'
            '-p:AllowedReferenceRelatedFileExtensions=.xml'
        )
    }
    else {
        @()
    }

    if ($ActionMode -eq 'publish') {
        $dotnetOptions = @(
            "-p:Optimize=$optimizeFlag"
            $symbolOptions
            '--configuration'
            $ConfigurationMode
            '--runtime'
            $rid
            '--self-contained'
            'false'
            '-p:PublishSingleFile=true'
            '-p:IncludeNativeLibrariesForSelfExtract=true'
        )
    }
    else {
        $dotnetOptions = @(
            "-p:Optimize=$optimizeFlag"
            $symbolOptions
            '--configuration'
            $ConfigurationMode
        )
    }

    Write-Host "os_mode: $OsMode, action_mode: $ActionMode, configuration_mode: $ConfigurationMode, arch_mode: $ArchMode, optimize: $optimizeFlag, rid: $rid, publish_path: $PublishPath"

    Remove-IfExists -Path $PublishPath

    Invoke-DotNet -Arguments @(
        'publish'
        $dotnetOptions
        '1.WebHost/ack/ack.csproj'
        '--output'
        ([System.IO.Path]::Combine($PublishPath, 'handstack', 'app'))
    )

    # Invoke-DotNet -Arguments @(
    #     $ActionMode
    #     $dotnetOptions
    #     '1.WebHost/agent/agent.csproj'
    #     '--output'
    #     ([System.IO.Path]::Combine($PublishPath, 'handstack', 'hosts', 'agent'))
    # )

    # Invoke-DotNet -Arguments @(
    #     $ActionMode
    #     $dotnetOptions
    #     '1.WebHost/deploy/deploy.csproj'
    #     '--output'
    #     ([System.IO.Path]::Combine($PublishPath, 'handstack', 'hosts', 'deploy'))
    # )

    # Invoke-DotNet -Arguments @(
    #     $ActionMode
    #     $dotnetOptions
    #     '1.WebHost/forbes/forbes.csproj'
    #     '--output'
    #     ([System.IO.Path]::Combine($PublishPath, 'handstack', 'hosts', 'forbes'))
    # )

    $cliProjects = @(
        @{ Project = '4.Tool/CLI/bundling/bundling.csproj'; Name = 'bundling' }
        @{ Project = '4.Tool/CLI/dotnet-installer/dotnet-installer.csproj'; Name = 'dotnet-installer' }
        @{ Project = '4.Tool/CLI/edgeproxy/edgeproxy.csproj'; Name = 'edgeproxy' }
        @{ Project = '4.Tool/CLI/dbplatform/dbplatform.csproj'; Name = 'dbplatform' }
        @{ Project = '4.Tool/CLI/handsonapp/handsonapp.csproj'; Name = 'handsonapp' }
        @{ Project = '4.Tool/CLI/updater/updater.csproj'; Name = 'updater' }
        @{ Project = '4.Tool/CLI/handstack/handstack.csproj'; Name = 'handstack' }
        @{ Project = '4.Tool/CLI/ports/ports.csproj'; Name = 'ports' }
    )

    foreach ($cliProject in $cliProjects) {
        if ($ActionMode -eq 'publish') {
            Invoke-DotNet -Arguments @(
                $ActionMode
                "-p:Optimize=$optimizeFlag"
                $symbolOptions
                '-p:PublishSingleFile=true'
                '--configuration'
                $ConfigurationMode
                '--runtime'
                $rid
                '--self-contained'
                'false'
                $cliProject.Project
                '--output'
                ([System.IO.Path]::Combine($PublishPath, 'handstack', 'tools', $cliProject.Name))
            )
        }
        else {
            Invoke-DotNet -Arguments @(
                $ActionMode
                "-p:Optimize=$optimizeFlag"
                $symbolOptions
                '--configuration'
                $ConfigurationMode
                $cliProject.Project
                '--output'
                ([System.IO.Path]::Combine($PublishPath, 'handstack', 'tools', $cliProject.Name))
            )
        }
    }

    $contractsPath = [System.IO.Path]::Combine($env:HANDSTACK_HOME, 'contracts')
    Remove-IfExists -Path $contractsPath

    $modules = @(
        @{ Project = '2.Modules/command/command.csproj'; Name = 'command' }
        @{ Project = '2.Modules/prompter/prompter.csproj'; Name = 'prompter' }
        @{ Project = '2.Modules/dbclient/dbclient.csproj'; Name = 'dbclient' }
        @{ Project = '2.Modules/graphclient/graphclient.csproj'; Name = 'graphclient' }
        @{ Project = '2.Modules/forwarder/forwarder.csproj'; Name = 'forwarder' }
        @{ Project = '2.Modules/apibridge/apibridge.csproj'; Name = 'apibridge' }
        @{ Project = '2.Modules/function/function.csproj'; Name = 'function' }
        @{ Project = '2.Modules/logger/logger.csproj'; Name = 'logger' }
        @{ Project = '2.Modules/repository/repository.csproj'; Name = 'repository' }
        @{ Project = '2.Modules/transact/transact.csproj'; Name = 'transact' }
        @{ Project = '2.Modules/wwwroot/wwwroot.csproj'; Name = 'wwwroot' }
    )

    foreach ($module in $modules) {
        Invoke-DotNet -Arguments @(
            'build'
            "-p:Optimize=$optimizeFlag"
            $symbolOptions
            '--configuration'
            $ConfigurationMode
            $module.Project
            '--output'
            ([System.IO.Path]::Combine($PublishPath, 'handstack', 'modules', $module.Name))
        )
    }

    if (Test-Path -LiteralPath $contractsPath) {
        Copy-DirectoryContents -Source $contractsPath -Destination ([System.IO.Path]::Combine($PublishPath, 'handstack', 'contracts'))
    }

    Copy-FileSet -SourceDirectory $scriptRoot -Pattern 'install.*' -DestinationDirectory ([System.IO.Path]::Combine($PublishPath, 'handstack'))
    Copy-FileSet -SourceDirectory $scriptRoot -Pattern 'THIRD-PARTY-NOTICES.md' -DestinationDirectory ([System.IO.Path]::Combine($PublishPath, 'handstack'))
    Copy-FileSet -SourceDirectory ([System.IO.Path]::Combine($scriptRoot, '2.Modules', 'function')) -Pattern 'package*.*' -DestinationDirectory ([System.IO.Path]::Combine($PublishPath, 'handstack'))

    $wwwrootJsPath = [System.IO.Path]::Combine($PublishPath, 'handstack', 'modules', 'wwwroot', 'wwwroot')
    Remove-IfExists -Path ([System.IO.Path]::Combine($wwwrootJsPath, 'lib'))

    foreach ($jsFile in @(
        'syn.bundle.js',
        'syn.bundle.min.js',
        'syn.controls.js',
        'syn.controls.min.js',
        'syn.scripts.js',
        'syn.scripts.min.js'
    )) {
        Remove-IfExists -Path ([System.IO.Path]::Combine($wwwrootJsPath, 'js', $jsFile))
    }

    foreach ($pattern in @('*.staticwebassets.endpoints.json', '*.staticwebassets.runtime.json')) {
        Get-ChildItem -Path ([System.IO.Path]::Combine($PublishPath, 'handstack')) -Filter $pattern -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object {
            Remove-IfExists -Path $_.FullName
        }
    }

    Get-ChildItem -Path ([System.IO.Path]::Combine($PublishPath, 'handstack')) -Recurse -Directory -Filter 'runtimes' -ErrorAction SilentlyContinue | ForEach-Object {
        Get-ChildItem -LiteralPath $_.FullName -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne $rid } | ForEach-Object {
            Remove-IfExists -Path $_.FullName
        }

        Get-ChildItem -LiteralPath $_.FullName -File -ErrorAction SilentlyContinue | ForEach-Object {
            Remove-IfExists -Path $_.FullName
        }
    }

    $assembliesSource = [System.IO.Path]::Combine($env:HANDSTACK_SRC, '3.Infrastructure', 'Assemblies')
    $assembliesDestination = [System.IO.Path]::Combine($PublishPath, 'handstack', 'assemblies')
    if (Test-Path -LiteralPath $assembliesSource) {
        Sync-DirectoryMirror -Source $assembliesSource -Destination $assembliesDestination
    }

    # wwwroot 정적 자산 최적화/난독화 (app, modules 하위 wwwroot를 찾아 동일 경로에 적용)
    # Invoke-Node -Arguments @(
    #     ([System.IO.Path]::Combine($scriptRoot, '4.Tool', 'CLI', 'node-cli', 'obfuscator', 'obfuscator.js'))
    #     'publish-optimize'
    #     '--root'
    #     ([System.IO.Path]::Combine($PublishPath, 'handstack'))
    # )

    if ($ConfigurationMode -eq 'Release') {
        Remove-PdbFiles -RootPath ([System.IO.Path]::Combine($PublishPath, 'handstack'))
    }

    Write-Host 'Publish completed successfully.'
    Write-Host "Output directory: $PublishPath"
}
catch {
    Write-Error "ERROR: publish.ps1 execution failed. $($_.Exception.Message)"
    exit 1
}
finally {
    Pop-Location
}
