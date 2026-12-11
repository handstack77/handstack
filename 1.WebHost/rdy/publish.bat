@echo off
setlocal EnableExtensions DisableDelayedExpansion

set "OUT_DIR=%~1"
if "%OUT_DIR%"=="" set "OUT_DIR=C:\tmp\rdy\app"
set "ACTION_MODE=%~2"
if "%ACTION_MODE%"=="" set "ACTION_MODE=publish"

for %%I in ("%OUT_DIR%") do set "OUT_FULL=%%~fI"
if "%OUT_FULL:~3%"=="" (
    echo Refusing to mirror into a drive root: "%OUT_FULL%"
    exit /b 2
)
if "%OUT_FULL:~-1%"=="\" set "OUT_FULL=%OUT_FULL:~0,-1%"

set "OUT_MARKER=.rdy-publish"
set "OUT_NONEMPTY="
if exist "%OUT_FULL%\" (
    for /f "delims=" %%F in ('dir /b /a "%OUT_FULL%" 2^>nul') do set "OUT_NONEMPTY=1"
)
if defined OUT_NONEMPTY if not exist "%OUT_FULL%\%OUT_MARKER%" (
    echo Refusing to mirror into a non-empty folder that rdy publish did not create: "%OUT_FULL%"
    echo Use an empty or new folder, or create an empty file named %OUT_MARKER% in it to allow mirroring.
    exit /b 2
)

if /I "%ACTION_MODE%"=="publish" (
    set "SOURCE_DIR=bin\Release\net10.0\win-x64\publish"
) else if /I "%ACTION_MODE%"=="build" (
    set "SOURCE_DIR=bin\Debug\net10.0\win-x64"
) else (
    echo Unsupported ACTION_MODE: %ACTION_MODE%. Use publish or build.
    exit /b 2
)

pushd "%~dp0"

if /I "%ACTION_MODE%"=="publish" (
    echo [1/2] dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
    dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
) else (
    echo [1/2] dotnet build -c Debug -t:Rebuild -r win-x64 -p:IncludeNativeLibrariesForSelfExtract=true
    dotnet build -c Debug -t:Rebuild -r win-x64 -p:IncludeNativeLibrariesForSelfExtract=true
)

if errorlevel 1 (
    echo %ACTION_MODE% failed.
    popd
    exit /b 1
)

echo [2/2] robocopy %SOURCE_DIR% -^> "%OUT_FULL%"
robocopy "%SOURCE_DIR%" "%OUT_FULL%" /MIR /XF "%OUT_MARKER%"
set "RC=%ERRORLEVEL%"

popd

if %RC% GEQ 8 (
    echo Copy failed with robocopy exit code %RC%.
    exit /b 1
)

if not exist "%OUT_FULL%\%OUT_MARKER%" type nul > "%OUT_FULL%\%OUT_MARKER%"

echo Done. Output: %OUT_FULL%
exit /b 0
