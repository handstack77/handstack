@echo off
chcp 65001 >nul

REM assemblies.bat
REM assemblies.ps1 에 위임합니다. 서명 키(.snk)가 없는 환경에서 서명 없이 만들려면 assemblies.bat --allow-unsigned

set "script_dir=%~dp0"
set "PS_ARGS="
if /i "%~1"=="--allow-unsigned" set "PS_ARGS=-AllowUnsigned"

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%script_dir%assemblies.ps1" %PS_ARGS%
if errorlevel 1 (
	echo assemblies.ps1 실행에 실패했습니다. 출력된 오류를 확인한 뒤 다시 실행하세요.
	exit /b 1
)
