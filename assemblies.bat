@echo off
chcp 65001 >nul

REM assemblies.bat
REM assemblies.ps1 에 위임합니다.

set "script_dir=%~dp0"

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%script_dir%assemblies.ps1"
if errorlevel 1 (
	echo assemblies.ps1 실행에 실패했습니다. 출력된 오류를 확인한 뒤 다시 실행하세요.
	exit /b 1
)
