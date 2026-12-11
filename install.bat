@echo off
chcp 65001 >nul

REM install.bat
REM 설치 전체를 install.ps1 에 위임합니다. 필수 프로그램 확인·설치, 빌드, lib.zip 해제, npm install, gulp 를 모두 install.ps1 이 수행하고
REM 각 단계가 실패하면 종료 코드 1 로 끝납니다.
REM --check-only 를 주면 필수 프로그램을 자동 설치하지 않고 확인만 하고 종료합니다.

set "script_dir=%~dp0"
set "PS_ARGS="
if /i "%~1"=="--check-only" set "PS_ARGS=-PrerequisitesOnly -CheckOnly"

if not exist "%script_dir%install.ps1" (
	echo install.ps1 파일을 찾을 수 없습니다. install.bat 이 있는 디렉토리에서 실행하세요.
	start "" "https://handstack.kr/docs/startup/install/필수-프로그램-설치하기#공식-설치-안내"
	exit /b 1
)

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%script_dir%install.ps1" %PS_ARGS%
if errorlevel 1 (
	echo 설치를 완료하지 못했습니다. 출력된 오류를 확인한 뒤 다시 실행하세요.
	exit /b 1
)
