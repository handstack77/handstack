@echo off
chcp 65001

setlocal EnableExtensions

REM publish.bat win build Debug x64
REM publish.bat linux build Debug x64
REM publish.bat osx build Debug x64
REM publish.bat osx build Debug arm64
REM publish.bat win build Debug x64 "..\custom-path"

REM 환경 변수가 비어 있으면 HANDSTACK_SRC는 스크립트 위치, HANDSTACK_HOME은 ..\build\handstack 으로 대체
if not defined HANDSTACK_SRC set "HANDSTACK_SRC=%~dp0"
if "%HANDSTACK_SRC:~-1%"=="\" set "HANDSTACK_SRC=%HANDSTACK_SRC:~0,-1%"

REM 값이 잘못되었으면 삭제/빌드 전에 중단
call :require_folder HANDSTACK_SRC "%HANDSTACK_SRC%"
if errorlevel 1 exit /b 1

if not defined HANDSTACK_HOME for %%I in ("%HANDSTACK_SRC%\..\build\handstack") do set "HANDSTACK_HOME=%%~fI"
if "%HANDSTACK_HOME:~-1%"=="\" set "HANDSTACK_HOME=%HANDSTACK_HOME:~0,-1%"
call :assert_not_root HANDSTACK_HOME "%HANDSTACK_HOME%"
if errorlevel 1 exit /b 1

if not exist "1.WebHost\ack\ack.csproj" goto :error_not_repo_root

REM win, linux, osx
set os_mode=%1
if "%os_mode%" == "" set os_mode=win

REM build, publish
set action_mode=%2
if "%action_mode%" == "" set action_mode=build

REM Debug, Release
set configuration_mode=%3
if "%configuration_mode%" == "" set configuration_mode=Release

REM x64, x86, arm64
set arch_mode=%4
if "%arch_mode%" == "" set arch_mode=x64

REM 사용자 지정 publish 경로
set "publish_path=%~5"
if not defined publish_path set "publish_path=%HANDSTACK_SRC%\..\publish\%os_mode%-%arch_mode%"
if "%publish_path:~-1%"=="\" set "publish_path=%publish_path:~0,-1%"

call :assert_not_root publish_path "%publish_path%"
if errorlevel 1 exit /b 1

if /I not "%action_mode%" == "build" if /I not "%action_mode%" == "publish" goto :error_action_mode

if /I not "%configuration_mode%" == "Debug" if /I not "%configuration_mode%" == "Release" goto :error_configuration

REM 설정에 따라 Optimize 옵션 설정
if "%configuration_mode%" == "Debug" (
    set optimize_flag=false
    set symbol_options=
) else (
    set optimize_flag=true
    set symbol_options=-p:DebugType=none -p:DebugSymbols=false -p:CopyOutputSymbolsToPublishDirectory=false -p:AllowedReferenceRelatedFileExtensions=.xml
)

REM Runtime Identifier 설정
set rid=
if "%os_mode%" == "win" (
    if "%arch_mode%" == "x64" set rid=win-x64
    if "%arch_mode%" == "x86" set rid=win-x86
    if "%arch_mode%" == "arm64" set rid=win-arm64
) else if "%os_mode%" == "linux" (
    if "%arch_mode%" == "x64" set rid=linux-x64
    if "%arch_mode%" == "arm64" set rid=linux-arm64
) else if "%os_mode%" == "osx" (
    if "%arch_mode%" == "x64" set rid=osx-x64
    if "%arch_mode%" == "arm64" set rid=osx-arm64
)

if not defined rid goto :error_rid

REM dotnet 명령어 옵션 설정
if "%action_mode%" == "publish" (
    set dotnet_options=-p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode% --runtime %rid% --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
) else (
    set dotnet_options=-p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode%
)

echo os_mode: %os_mode%, action_mode: %action_mode%, configuration_mode: %configuration_mode%, arch_mode: %arch_mode%, optimize: %optimize_flag%, rid: %rid%, publish_path: %publish_path%

if exist "%publish_path%" (
    rmdir /s /q "%publish_path%" || goto :error
)

if "%action_mode%" == "publish" (
    set cli_dotnet_options=-p:Optimize=%optimize_flag% %symbol_options% -p:PublishSingleFile=true --configuration %configuration_mode% --runtime %rid% --self-contained false
) else (
    set cli_dotnet_options=-p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode%
)

set "cli_output_root=%publish_path%\handstack\tools"

REM WebHost 프로젝트들 빌드/퍼블리시
dotnet publish %dotnet_options% 1.WebHost\ack\ack.csproj --output "%publish_path%\handstack\app"
if errorlevel 1 goto :error
REM dotnet %action_mode% %dotnet_options% 1.WebHost\agent\agent.csproj --output %publish_path%\handstack\hosts\agent
REM dotnet %action_mode% %dotnet_options% 1.WebHost\deploy\deploy.csproj --output %publish_path%\handstack\hosts\deploy
REM dotnet %action_mode% %dotnet_options% 1.WebHost\forbes\forbes.csproj --output %publish_path%\handstack\hosts\forbes

dotnet %action_mode% %cli_dotnet_options% 4.Tool\CLI\bundling\bundling.csproj --output "%cli_output_root%\bundling"
if errorlevel 1 goto :error
dotnet %action_mode% %cli_dotnet_options% 4.Tool\CLI\dotnet-installer\dotnet-installer.csproj --output "%cli_output_root%\dotnet-installer"
if errorlevel 1 goto :error
dotnet %action_mode% %cli_dotnet_options% 4.Tool\CLI\edgeproxy\edgeproxy.csproj --output "%cli_output_root%\edgeproxy"
if errorlevel 1 goto :error
dotnet %action_mode% %cli_dotnet_options% 4.Tool\CLI\dbplatform\dbplatform.csproj --output "%cli_output_root%\dbplatform"
if errorlevel 1 goto :error
dotnet %action_mode% %cli_dotnet_options% 4.Tool\CLI\handsonapp\handsonapp.csproj --output "%cli_output_root%\handsonapp"
if errorlevel 1 goto :error
dotnet %action_mode% %cli_dotnet_options% 4.Tool\CLI\handstack\handstack.csproj --output "%cli_output_root%\handstack"
if errorlevel 1 goto :error
dotnet %action_mode% %cli_dotnet_options% 4.Tool\CLI\ports\ports.csproj --output "%cli_output_root%\ports"
if errorlevel 1 goto :error
dotnet %action_mode% %cli_dotnet_options% 4.Tool\CLI\updater\updater.csproj --output "%cli_output_root%\updater"
if errorlevel 1 goto :error

REM Contracts 폴더 정리
set "contracts_path=%HANDSTACK_HOME%\contracts"
if exist "%contracts_path%" (
    rmdir /s /q "%contracts_path%" || goto :error
)

REM 모듈 빌드 (빌드 모드에서만, 퍼블리시는 위에서 처리됨)
dotnet build -p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode% 2.Modules\command\command.csproj --output "%publish_path%\handstack\modules\command"
if errorlevel 1 goto :error
dotnet build -p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode% 2.Modules\prompter\prompter.csproj --output "%publish_path%\handstack\modules\prompter"
if errorlevel 1 goto :error
dotnet build -p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode% 2.Modules\dbclient\dbclient.csproj --output "%publish_path%\handstack\modules\dbclient"
if errorlevel 1 goto :error
dotnet build -p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode% 2.Modules\graphclient\graphclient.csproj --output "%publish_path%\handstack\modules\graphclient"
if errorlevel 1 goto :error
dotnet build -p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode% 2.Modules\forwarder\forwarder.csproj --output "%publish_path%\handstack\modules\forwarder"
if errorlevel 1 goto :error
dotnet build -p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode% 2.Modules\apibridge\apibridge.csproj --output "%publish_path%\handstack\modules\apibridge"
if errorlevel 1 goto :error
dotnet build -p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode% 2.Modules\function\function.csproj --output "%publish_path%\handstack\modules\function"
if errorlevel 1 goto :error
dotnet build -p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode% 2.Modules\logger\logger.csproj --output "%publish_path%\handstack\modules\logger"
if errorlevel 1 goto :error
dotnet build -p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode% 2.Modules\repository\repository.csproj --output "%publish_path%\handstack\modules\repository"
if errorlevel 1 goto :error
dotnet build -p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode% 2.Modules\transact\transact.csproj --output "%publish_path%\handstack\modules\transact"
if errorlevel 1 goto :error
dotnet build -p:Optimize=%optimize_flag% %symbol_options% --configuration %configuration_mode% 2.Modules\wwwroot\wwwroot.csproj --output "%publish_path%\handstack\modules\wwwroot"
if errorlevel 1 goto :error

REM 파일 복사 (robocopy 종료 코드 8 이상이 실패)
if exist "%HANDSTACK_HOME%\contracts" (
    robocopy "%HANDSTACK_HOME%\contracts" "%publish_path%\handstack\contracts" /s /e /copy:dat
    if errorlevel 8 goto :error
)
robocopy . "%publish_path%\handstack" install.* /copy:dat
if errorlevel 8 goto :error
robocopy . "%publish_path%\handstack" THIRD-PARTY-NOTICES.md /copy:dat
if errorlevel 8 goto :error
robocopy 2.Modules\function "%publish_path%\handstack" package*.* /copy:dat
if errorlevel 8 goto :error

REM wwwroot 정리
set "wwwroot_js_path=%publish_path%\handstack\modules\wwwroot\wwwroot"

if exist "%wwwroot_js_path%\lib" (
    rmdir /s /q "%wwwroot_js_path%\lib" || goto :error
)

del /F /Q "%wwwroot_js_path%\js\syn.bundle.js" 2>nul
del /F /Q "%wwwroot_js_path%\js\syn.bundle.min.js" 2>nul
del /F /Q "%wwwroot_js_path%\js\syn.controls.js" 2>nul
del /F /Q "%wwwroot_js_path%\js\syn.controls.min.js" 2>nul
del /F /Q "%wwwroot_js_path%\js\syn.scripts.js" 2>nul
del /F /Q "%wwwroot_js_path%\js\syn.scripts.min.js" 2>nul

for /r "%publish_path%\handstack" %%f in (*.staticwebassets.endpoints.json *.staticwebassets.runtime.json) do (
    if exist "%%f" (
        del /F /Q "%%f" 2>nul
    )
)

REM runtimes 디렉토리 정리: 현재 publish 대상 RID(%rid%)만 유지
for /d /r "%publish_path%\handstack" %%d in (runtimes) do (
    if exist "%%d" (
        for /d %%r in (%%d\*) do (
            if /I not "%%~nxr"=="%rid%" (
                rmdir /s /q "%%r" 2>nul
            )
        )
        for %%f in (%%d\*) do (
            if not exist "%%f\" del /F /Q "%%f" 2>nul
        )
    )
)

robocopy "%HANDSTACK_SRC%\3.Infrastructure\Assemblies" "%publish_path%\handstack\assemblies" /MIR /NFL /NDL /NJH /NJS /NC /NS /NP
if errorlevel 8 goto :error

REM wwwroot 정적 자산 최적화/난독화 (app, modules 하위 wwwroot를 찾아 동일 경로에 적용)
REM node 4.Tool\CLI\node-cli\obfuscator\obfuscator.js publish-optimize --root "%publish_path%\handstack"

if /I "%configuration_mode%" == "Release" if exist "%publish_path%\handstack" del /F /S /Q "%publish_path%\handstack\*.pdb" >nul 2>nul

echo "Publish completed successfully."
echo "Output directory: %publish_path%"

exit /b 0

:error
echo [오류] publish 단계가 실패했습니다. 위 출력을 확인하세요.
exit /b 1

:error_not_repo_root
echo [오류] 저장소 루트에서 실행해야 합니다. 현재 위치: %cd%
exit /b 1

:error_action_mode
echo [오류] 지원하지 않는 작업 모드입니다: %action_mode% [build, publish]
exit /b 1

:error_configuration
echo [오류] 지원하지 않는 구성입니다: %configuration_mode% [Debug, Release]
exit /b 1

:error_rid
echo [오류] 지원하지 않는 OS/아키텍처 조합입니다: %os_mode%/%arch_mode%
exit /b 1

:assert_not_root
if "%~2"=="" goto :assert_not_root_empty
for %%I in ("%~2") do set "root_check_drive=%%~dI"
for %%I in ("%~2") do set "root_check_path=%%~pI"
if /I "%~2"=="%root_check_drive%" goto :assert_not_root_failed
if "%root_check_path%"=="\" goto :assert_not_root_failed
exit /b 0

:assert_not_root_empty
echo [오류] %~1 값이 비어 있습니다.
exit /b 1

:assert_not_root_failed
echo [오류] %~1 값이 드라이브 루트입니다: %~2
exit /b 1

:require_folder
call :assert_not_root %1 %2
if errorlevel 1 exit /b 1
if not exist "%~2\" goto :require_folder_missing
exit /b 0

:require_folder_missing
echo [오류] %~1 폴더를 찾을 수 없습니다: %~2
exit /b 1
